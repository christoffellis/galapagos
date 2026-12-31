# PDF documentation

`build.py` turns the Markdown listed in `manifest.json` into PDFs. The Markdown next to the code stays the source:
edit it there, not the generated LaTeX. Abstracts are in `manifest.json` and introductions in `intro/`.

| Document | Id |
|---|---|
| Creature evolution sim | `creature-sim` |
| Tribal stage | `tribal` |
| Pond sim | `pond` |
| PlanetForge | `planetforge` |
| All four together | `complete` |

## Build

On Ubuntu:

```
sudo apt-get install pandoc latexmk texlive-xetex texlive-latex-extra fonts-dejavu fonts-noto-cjk
python3 docs/build.py                    # all five PDFs
python3 docs/build.py tribal             # one document
python3 docs/build.py tribal/buildings   # one page on its own
python3 docs/build.py tribal/language    # the language system on its own
python3 docs/build.py --list             # every id
```

PDFs go to `docs/_build/pdf/`.

## In GitHub Actions

- The **Docs** workflow builds on pushes to the `docs` branch and on pull requests that touch the docs. The PDFs are
  an artifact of the run.
- To export single pages there, use **Actions > Docs > Run workflow** and give the ids.
- The **Build** workflow calls it too: every release gets the five PDFs, and itch.io gets them in the `docs` channel.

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

`split` makes each `##` section its own page. Add the id to `complete.docs` to include it in the combined PDF.
