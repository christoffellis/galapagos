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

function Image(el)
  if not el.src:match("^%a[%w+.-]*:") then el.src = resolve(el.src) end
  return el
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
  if FORMAT ~= "latex" then return nil end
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

-- The main font has no Chinese characters: switch font for them.
function Str(el)
  if FORMAT ~= "latex" then return nil end
  local out, run, cjk, found = {}, {}, false, false
  local function flush()
    if #run == 0 then return end
    local text = table.concat(run)
    out[#out + 1] = cjk and pandoc.RawInline("latex", "{\\cjk " .. text .. "}") or pandoc.Str(text)
    run = {}
  end
  for _, c in utf8.codes(el.text) do
    local is = c >= 0x3000 and c <= 0x9FFF
    if is ~= cjk then flush(); cjk = is end
    found = found or is
    run[#run + 1] = utf8.char(c)
  end
  flush()
  if found then return out end
end
