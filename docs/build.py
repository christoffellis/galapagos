#!/usr/bin/env python3
"""Build the Galapagos PDFs and website from the Markdown listed in manifest.json.

    python docs/build.py                      every document in the manifest
    python docs/build.py language             just this document
    python docs/build.py language/system      one page on its own
    python docs/build.py --list               every document and page id
    python docs/build.py --site               the web version, in docs/_build/site/

Needs pandoc, latexmk, XeLaTeX and the DejaVu and Noto CJK fonts. Output goes to docs/_build/pdf/.
"""
import argparse, html, json, os, re, shutil, subprocess, sys
from pathlib import Path

DOCS = Path(__file__).resolve().parent
ROOT = DOCS.parent
BUILD = DOCS / "_build"


def git_ref():
    if os.environ.get("GITHUB_SHA"):
        return os.environ["GITHUB_SHA"]
    r = subprocess.run(["git", "rev-parse", "HEAD"], cwd=ROOT, capture_output=True, text=True)
    return r.stdout.strip() or "main"


def slug(text):
    return re.sub(r"[^a-z0-9]+", "-", text.lower()).strip("-")


def clean(md):
    """Drop navigation that only makes sense when browsing the Markdown."""
    md = re.sub(r"^Part of the \[Evolution Replay docs\].*?(?:\n\n|\Z)", "", md, flags=re.M | re.S)
    md = re.sub(r"^\*\*Contents\*\*.*?\n\n(?:[ \t]*[-*] .*\n|[ \t]+\S.*\n)+", "", md, flags=re.M)
    # LaTeX numbers the headings itself
    return re.sub(r"^(#{2,4}) \d+[a-z]?\.\s+", r"\1 ", md, flags=re.M)


def split_h2(md):
    """[(title or None, body)] split at level-2 headings outside code fences."""
    pages, title, lines, fenced = [], None, [], False
    for line in md.splitlines():
        if line.lstrip().startswith("```"):
            fenced = not fenced
        if not fenced and line.startswith("## "):
            pages.append((title, "\n".join(lines)))
            title, lines = line[3:].strip(), []
        else:
            lines.append(line if fenced or not line.startswith("###") or title is None else line[1:])
    pages.append((title, "\n".join(lines)))
    return pages


def load_pages(doc):
    """Each page is one chapter, and can be exported on its own."""
    pages = []
    for src in doc["sources"]:
        path = ROOT / src["path"]
        if not path.is_file():
            sys.exit(f"manifest.json: {src['path']} does not exist")
        md = clean(path.read_text(encoding="utf-8-sig"))
        m = re.match(r"\s*# (.+)\n", md)
        h1 = m.group(1).strip() if m else src["id"]
        body = md[m.end():] if m else md
        folder = os.path.dirname(src["path"])
        if src.get("split"):
            for title, text in split_h2(body):
                if title is None:
                    if not text.strip():
                        continue
                    title = src.get("title", "Overview")
                    pid = "overview"
                else:
                    pid = slug(re.sub(r"\s*\(.*?\)", "", title))
                # the overview is unnumbered, so chapter N stays the source's section N
                mark = " {.unnumbered}" if pid == "overview" else ""
                pages.append(dict(id=pid, md=f"# {title}{mark}\n\n{text}\n", dir=folder))
        else:
            # a lone "##" only repeats the title: drop it and move its subsections up
            if len(split_h2(body)) == 2:
                body = re.sub(r"^## .*\n", "", body, count=1, flags=re.M)
                body = re.sub(r"^##(#+ )", r"#\1", body, flags=re.M)
            pages.append(dict(id=src["id"], md=f"# {src.get('title', h1)}\n\n{body}", dir=folder))
    ids = [p["id"] for p in pages]
    dupes = sorted({i for i in ids if ids.count(i) > 1})
    if dupes:
        sys.exit(f"{doc['id']}: two pages share the id {', '.join(dupes)}")
    return pages


def pandoc(md, folder, repo, args, reader="gfm-gfm_auto_identifiers+attributes"):
    env = dict(os.environ, DOC_DIR=folder, DOC_BASE=f"{repo}/blob/{git_ref()}/")
    r = subprocess.run(
        ["pandoc", "-f", reader, *args, "--no-highlight", "--lua-filter", str(DOCS / "filters.lua")],
        input=md, capture_output=True, text=True, env=env)
    if r.returncode:
        sys.exit(r.stderr)
    return r.stdout


def to_latex(md, folder, repo):
    return pandoc(md, folder, repo, ["-t", "latex", "--top-level-division=chapter"])


STYLE = """
:root{color-scheme:light dark}
body{font:17px/1.6 system-ui,sans-serif;max-width:46rem;margin:0 auto;padding:1.5rem 1rem 5rem;overflow-wrap:break-word}
h1,h2,h3,h4{line-height:1.25;margin-top:2em}
img{max-width:100%;height:auto;background:#fff}
table{display:block;overflow-x:auto;border-collapse:collapse;font-size:.9em}
th,td{border:1px solid #8886;padding:.35em .6em;text-align:left;vertical-align:top}
pre{overflow-x:auto;padding:.8em;background:#8881;border-radius:6px}
code{font-size:.9em}
nav ul{list-style:none;padding-left:0}
nav .sub{padding-left:1.2em}
"""


def html_page(title, body):
    return ("<!doctype html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n"
            "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n"
            f"<title>{html.escape(title)}</title>\n<style>{STYLE}</style>\n</head>\n<body>\n{body}\n</body>\n</html>\n")


def build_site(man, docs, version):
    """A web version of every document in the manifest, with its PDF if that has been built."""
    site, repo = BUILD / "site", man["repo"]
    shutil.rmtree(site, ignore_errors=True)
    site.mkdir(parents=True)
    links = []
    for d in docs.values():
        pages = load_pages(d)
        body = "".join(pandoc(p["md"], p["dir"], repo, ["-t", "html5", f"--id-prefix={p['id']}-"], "gfm+attributes")
                       for p in pages)
        for image in re.findall(r'<img\s[^>]*?src="([^"]+)"', body):
            if re.match(r"[a-z]+:", image):
                continue
            if not (ROOT / image).is_file():
                sys.exit(f"{d['id']}: image {image} does not exist")
            (site / image).parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(ROOT / image, site / image)
        toc = "".join(f'<li class="{"sub" if level == "2" else ""}"><a href="#{i}">{re.sub("<[^>]+>", "", text)}</a></li>'
                      for level, i, text in re.findall(r'<h([12])[^>]*\sid="([^"]+)"[^>]*>(.*?)</h\1>', body, re.S))
        pdf = BUILD / "pdf" / f"Galapagos-Docs-{d['id']}.pdf"
        download = ""
        if pdf.is_file():
            shutil.copyfile(pdf, site / pdf.name)
            download = f'<p><a href="{pdf.name}">Download as PDF</a></p>'
        intro = pandoc(d["abstract"], "docs", repo, ["-t", "html5"])
        if d.get("intro"):
            intro += pandoc((DOCS / d["intro"]).read_text(encoding="utf-8"), "docs/intro", repo,
                            ["-t", "html5", "--id-prefix=intro-"])
        title = html.escape(d["title"])
        (site / f"{d['id']}.html").write_text(html_page(d["title"],
            f'<p><a href="index.html">{html.escape(man["title"])}</a></p>\n<h1>{title}</h1>\n'
            f"{download}{intro}\n<nav><ul>{toc}</ul></nav>\n{body}"), encoding="utf-8")
        links.append(f'<li><a href="{d["id"]}.html">{title}</a></li>')
    (site / "index.html").write_text(html_page(man["title"],
        f'<h1>{html.escape(man["title"])}</h1>\n<p>{html.escape(man["author"])}</p>\n<ul>{"".join(links)}</ul>\n'
        f"<p><small>Version {html.escape(version[:12])}</small></p>"), encoding="utf-8")
    print(site.relative_to(ROOT))


def title_page(title, subtitle, author, version):
    return (r"\begin{titlepage}\centering\vspace*{5cm}"
            rf"{{\Huge\sffamily\bfseries {title}\par}}\vspace{{1em}}{{\Large\sffamily {subtitle}\par}}"
            rf"\vspace{{3em}}{{\large {author}\par}}\vfill{{\small {version}\par}}\end{{titlepage}}" + "\n")


def front(doc, repo):
    """Abstract and introduction (if it has one) of one document."""
    intro_tex = ""
    if doc.get("intro"):
        intro = (DOCS / doc["intro"]).read_text(encoding="utf-8")
        intro_tex = to_latex(intro, "docs/intro", repo).replace(r"\chapter{", r"\chapter*{")
    return r"\chapter*{Abstract}" + "\n" + to_latex(doc["abstract"], "docs", repo) + intro_tex


def compile_pdf(name, body):
    tex_dir, pdf_dir = BUILD / "tex" / name, BUILD / "pdf"
    tex_dir.mkdir(parents=True, exist_ok=True)
    pdf_dir.mkdir(parents=True, exist_ok=True)
    preamble = (DOCS / "preamble.tex").read_text(encoding="utf-8")
    (tex_dir / f"{name}.tex").write_text(
        preamble + "\\begin{document}\n" + body + "\\end{document}\n", encoding="utf-8")
    # TeX won't read outside its own folder, so bring the images to it
    for image in re.findall(r"\\includegraphics(?:\[[^\]]*\])?\{([^}]+)\}", body):
        if not (ROOT / image).is_file():
            sys.exit(f"{name}: image {image} does not exist")
        (tex_dir / image).parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(ROOT / image, tex_dir / image)
    r = subprocess.run(
        ["latexmk", "-xelatex", "-interaction=nonstopmode", "-halt-on-error", f"{name}.tex"],
        cwd=tex_dir, capture_output=True, text=True, errors="replace")
    if r.returncode:
        print(r.stdout[-4000:], file=sys.stderr)
        sys.exit(f"LaTeX failed for {name}; log: {tex_dir / (name + '.log')}")
    log = (tex_dir / f"{name}.log").read_text(errors="replace")
    missing = sorted(set(re.findall(r"Missing character: There is no (\S+)", log)))
    if missing:
        print(f"warning: {name}: no glyph for {' '.join(missing)}")
    out = pdf_dir / f"Galapagos-Docs-{name}.pdf"
    (tex_dir / f"{name}.pdf").replace(out)
    print(out.relative_to(ROOT))


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("targets", nargs="*", help="document ids, 'complete', or document/page")
    ap.add_argument("--list", action="store_true")
    ap.add_argument("--site", action="store_true", help="build the web version instead of PDFs")
    ap.add_argument("--version", default=os.environ.get("DOC_VERSION") or "draft")
    args = ap.parse_args()

    man = json.loads((DOCS / "manifest.json").read_text(encoding="utf-8"))
    docs = {d["id"]: d for d in man["docs"]}
    complete, repo, author = man.get("complete"), man["repo"], man["author"]
    version = f"Version {args.version}"

    if args.list:
        for d in docs.values():
            print(d["id"])
            for p in load_pages(d):
                print(f"  {d['id']}/{p['id']}")
        if complete:
            print(complete["id"])
        return

    if args.site:
        build_site(man, docs, args.version)
        return

    for target in args.targets or [*docs, *([complete["id"]] if complete else [])]:
        doc_id, _, page_id = target.partition("/")
        if complete and target == complete["id"]:
            body = title_page(man["title"], complete["subtitle"], author, version) + "\\tableofcontents\n"
            for i in complete["docs"]:
                d = docs[i]
                body += rf"\part{{{d['title']}}}" + "\n\\setcounter{chapter}{0}\n" + front(d, repo)
                body += "".join(to_latex(p["md"], p["dir"], repo) for p in load_pages(d))
            compile_pdf(complete["id"], body)
            continue
        if doc_id not in docs:
            sys.exit(f"unknown document '{doc_id}' (try --list)")
        d = docs[doc_id]
        pages = load_pages(d)
        if page_id:
            page = next((p for p in pages if p["id"] == page_id), None)
            if not page:
                sys.exit(f"unknown page '{target}' (try --list)")
            body = rf"{{\small\sffamily {man['title']} · {d['title']} · {version}\par}}" + "\n"
            body += to_latex(page["md"], page["dir"], repo)
            compile_pdf(f"{doc_id}-{page_id}", body)
        else:
            body = title_page(d["title"], man["title"], author, version) + "\\tableofcontents\n"
            body += front(d, repo) + "".join(to_latex(p["md"], p["dir"], repo) for p in pages)
            compile_pdf(doc_id, body)


if __name__ == "__main__":
    main()
