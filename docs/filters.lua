-- Relative links become GitHub links, so they still work in a PDF that was exported on its own.
local base = os.getenv("DOC_BASE")   -- https://github.com/owner/repo/blob/<ref>/
local dir = os.getenv("DOC_DIR")     -- the source file's folder, relative to the repo root

local function resolve(target)
  local parts = {}
  for p in (dir .. "/" .. target):gmatch("[^/]+") do
    if p == ".." then table.remove(parts) elseif p ~= "." then parts[#parts + 1] = p end
  end
  return table.concat(parts, "/")
end

function Link(el)
  if el.target:match("^#") then return el.content end
  if not el.target:match("^%a[%w+.-]*:") then el.target = base .. resolve(el.target) end
  return el
end

-- Long identifiers and paths in `code` may break after punctuation instead of running off the page.
local special = {["\\"]="\\textbackslash{}", ["{"]="\\{", ["}"]="\\}", ["$"]="\\$", ["&"]="\\&",
  ["#"]="\\#", ["_"]="\\_", ["%"]="\\%", ["^"]="\\textasciicircum{}", ["~"]="\\textasciitilde{}",
  ["-"]="-{}", ["<"]="\\textless{}", [">"]="\\textgreater{}"}

function Code(el)
  local out = {}
  for _, c in utf8.codes(el.text) do
    local ch = utf8.char(c)
    out[#out + 1] = special[ch] or ch
    if ch:match("[/._,=(]") then out[#out + 1] = "\\allowbreak{}" end
  end
  return pandoc.RawInline("latex", "\\texttt{" .. table.concat(out) .. "}")
end

-- Size every table's columns by what's in them, so wide tables wrap inside the page.
function Table(tbl)
  local longest = {}
  local function measure(rows)
    for _, row in ipairs(rows) do
      for i, cell in ipairs(row.cells) do
        local n = utf8.len(pandoc.utils.stringify(cell.contents)) or 0
        longest[i] = math.max(longest[i] or 6, n)
      end
    end
  end
  measure(tbl.head.rows)
  for _, body in ipairs(tbl.bodies) do measure(body.body) end
  local weight, total = {}, 0
  for i = 1, #tbl.colspecs do
    weight[i] = math.min(longest[i] or 6, 90) ^ 0.7   -- damped: short columns stay readable
    total = total + weight[i]
  end
  for i = 1, #tbl.colspecs do tbl.colspecs[i] = {tbl.colspecs[i][1], weight[i] / total} end
  return tbl
end
