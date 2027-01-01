# PDF documentation

`build.py` turns the Markdown listed in `manifest.json` into PDFs. The Markdown next to the code stays the source:
edit it there, not the generated LaTeX. Abstracts are in `manifest.json` and introductions in `intro/`.

Only the **tribal language system** (`language`) is published for now.

`manifest.full.json` is the parked list of everything else (`creature-sim`, `tribal`, `pond`, `planetforge` and the
combined `complete`). It isn't read by the build. When those are ready, copy its entries back into `manifest.json`,
and keep `language` out or in as you like (it is also a page of `tribal` there).

## Build

On Ubuntu:

```
sudo apt-get install pandoc latexmk texlive-xetex texlive-latex-extra fonts-dejavu fonts-noto-cjk
python3 docs/build.py                    # everything in the manifest
python3 docs/build.py language           # one document
python3 docs/build.py language/system    # one page on its own
python3 docs/build.py --list             # every id
```

PDFs go to `docs/_build/pdf/`.

## In GitHub Actions

- The **Pages** workflow runs on pushes to the `docs` branch. It builds the PDFs and publishes the website, with the
  PDFs as downloads, at <https://christoffellis.github.io/galapagos/>.
- The **Docs** workflow builds the PDFs on pull requests that touch the docs. They are an artifact of the run.
- To export single pages there, use **Actions > Docs > Run workflow** and give the ids.
- The **Build** workflow calls it too: every release gets the PDFs, and itch.io gets them in the `docs` channel.

## Adding a sub-project

Write its Markdown (one `#` title, `##` sections), then add an entry to `docs` in `manifest.json`:

```json
{
  "id": "tool-explorer",
  "title": "Tool Explorer",
  "abstract": "One paragraph.",
  "intro": "intro/tool-explorer.md",
  "sources": [{"id": "tool", "path": "path/to/README.md", "split": true}]
}
```

`split` makes each `##` section its own page. With a `complete` entry (see `manifest.full.json`), add the id to `complete.docs` to include it in the combined PDF.
