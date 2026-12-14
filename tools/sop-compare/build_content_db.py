"""Build SOP-body database from exported paragraphs.

Source : data/sop_body_raw.json  (read-only COM export of encrypted docx)
Output : data/sop_content.db

Key rules:
  - Method codes appear only as source metadata; they are NEVER used for comparison.
  - Each paragraph is assigned to (project, item, section, seq_in_section).
  - A "row key" (section|seq) aligns the same paragraph position across projects.
  - Multi-item documents (quality transfer files) are split at item-heading lines.
"""
import json
import re
import sqlite3
from pathlib import Path

BASE = Path(__file__).resolve().parent
RAW = BASE / "data" / "sop_body_all.json"
DB = BASE / "data" / "sop_content.db"

ITEM_RULES = [
    ("HCP", ["宿主细胞蛋白质残留", "宿主细胞蛋白残留", "hcp"]),
    ("DNA", ["外源性dna", "外源dna", "dna残留"]),
    ("ProA", ["蛋白a残留", "proa"]),
    ("支原体", ["支原体"]),
    ("内毒素", ["内毒素"]),
    ("IgF/Carryover", ["igf-1", "igf1", "carryover"]),
    ("糖型", ["n糖谱", "n-糖谱", "糖谱", "糖型"]),
    ("唾液酸含量", ["唾液酸"]),
    ("表达量", ["表达量"]),
    ("蛋白质含量", ["蛋白质含量", "蛋白含量"]),
    ("Gross content", ["grosscontent"]),
    ("不溶性微粒", ["不溶性微粒"]),
    ("可见异物", ["可见异物"]),
    ("渗透压", ["渗透压"]),
    ("水分", ["水分"]),
    ("pH", ["ph测定", "ph值"]),
    ("外观", ["外观"]),
    ("装量/装量差异", ["装量"]),
    ("含量均匀度", ["含量均匀度"]),
]
ITEM_ORDER = {name: i for i, (name, _) in enumerate(ITEM_RULES)}

CODE_RE = re.compile(r"(?:QLS?[A-Z]?\d{3,6}[A-Z]?|PSB\d{3,5}[A-Z]?|QLF\d{3,6})", re.I)
SECTION_WORDS = [
    "检验目的和原理", "检验目的", "目的和原理", "原理", "试剂", "仪器", "设备",
    "测定方法", "检测方法", "样品处理", "供试品处理", "结果计算", "系统适用性",
    "合格标准", "质量标准", "判定标准", "注意事项", "方法确认", "适用范围",
]
# a short line that looks like a section heading
SECTION_EXACT = {re.sub(r"\s+", "", w).lower() for w in SECTION_WORDS}
MULTI_HINT = ["质量转移", "转移文件", "注册转移", "质量研究技术转移", "质量标准"]


def norm(s):
    return re.sub(r"\s+", "", str(s)).lower()


def project_from_path(rel):
    parts = rel.replace("\\", "/").split("/")
    for p in reversed(parts[:-1]):
        codes = CODE_RE.findall(p)
        if codes:
            return codes[-1].upper()
    codes = CODE_RE.findall(rel)
    return codes[-1].upper() if codes else None


def item_from_text(text):
    t = norm(text)
    hits = [name for name, kws in ITEM_RULES if any(norm(k) in t for k in kws)]
    return hits


def looks_like_item_heading(text):
    """A real SOP title line: starts with an item name (+ optional SOP suffix).

    Rejects table-of-contents rows and body sentences that merely mention an item.
    """
    s = text.strip()
    if len(s) > 45 or len(s) < 2:
        return None
    # reject TOC lines: trailing page number, or leading numbering with dots
    if re.search(r"\s+\d{1,3}$", s) and not re.search(r"[方法检查测定检测]$", s):
        return None
    # leading numbering like "2.3.1 " is a TOC/heading but not an item title
    core = re.sub(r"^\d+(?:\.\d+)*\s*[、.)]?\s*", "", s).strip()
    if not core or len(core) > 30:
        return None
    # must begin with an item keyword (allow "项目" prefix)
    core_n = norm(core)
    core_n = re.sub(r"^.{0,6}项目", "", core_n)
    for item, kws in ITEM_RULES:
        for kw in kws:
            kn = norm(kw)
            if core_n.startswith(kn):
                rest = core_n[len(kn):]
                # allowed suffixes: 检查/测定/检测方法/含量测定/方法 etc.
                if rest == "" or len(rest) <= 14 and any(
                    x in rest for x in ["方法", "检查", "测定", "检测", "sop", "含量", "试验"]
                ):
                    return item
    return None


def section_key(text):
    s = text.strip()
    m = re.match(r"^\d+(?:\.\d+){0,3}\s*[、.)]?\s*(.+)$", s)
    if m:
        rest = m.group(1).strip()
        if len(rest) <= 30 and not re.search(r"[。；;]$", rest):
            return norm(rest)[:40]
    bare = norm(s)
    if len(s) <= 26:
        for w in SECTION_WORDS:
            nw = norm(w)
            if bare == nw or (bare.startswith(nw) and len(bare) <= len(nw) + 14):
                return nw
    return None


def split_document(d):
    """Return list of (item, section, seq, text, is_heading)."""
    rel = d["rel"]
    filename = rel.replace("\\", "/").split("/")[-1]
    paras = d.get("paragraphs") or []
    fname_items = item_from_text(filename)
    is_multi = any(h in filename for h in MULTI_HINT)

    result = []
    current_item = fname_items[0] if len(fname_items) == 1 else None
    section = "正文"
    seq = 0

    for p in paras:
        text = (p.get("text") or "").strip()
        if not text:
            continue
        if is_multi:
            hi = looks_like_item_heading(text)
            if hi:
                current_item = hi
                section = "正文"
                seq = 0
                result.append((hi, "章节标题", 0, text, True))
                continue
        sk = section_key(text)
        if sk:
            section = sk
            seq = 0
            result.append((current_item or "未分类", "章节标题", 0, text, True))
            continue
        seq += 1
        items = [current_item] if current_item else item_from_text(text)
        if not items:
            items = ["未分类"]
        for it in items[:3]:  # a paragraph may mention several items; keep top 3
            result.append((it, section, seq, text, False))
    return result


def institute_from_path(rel):
    r = rel.replace("\\", "/")
    if "一所" in r:
        return "一所"
    if "二所" in r:
        return "二所"
    return "平台"


def main():
    data = json.loads(RAW.read_text(encoding="utf-8"))
    print("exported", data.get("done"), "/", data.get("total"), "at", data.get("exportedAt"))

    if DB.exists():
        DB.unlink()
    c = sqlite3.connect(DB)
    c.executescript("""
      PRAGMA journal_mode=WAL;
      CREATE TABLE projects (
        code TEXT PRIMARY KEY, institute TEXT NOT NULL, doc_count INTEGER NOT NULL DEFAULT 0
      );
      CREATE TABLE docs (
        id INTEGER PRIMARY KEY, project_code TEXT NOT NULL, institute TEXT NOT NULL,
        rel_path TEXT NOT NULL, file_name TEXT NOT NULL, is_platform INTEGER NOT NULL DEFAULT 0,
        para_count INTEGER NOT NULL DEFAULT 0
      );
      CREATE TABLE items (
        name TEXT PRIMARY KEY, sort_order INTEGER NOT NULL, paragraph_count INTEGER NOT NULL DEFAULT 0,
        project_count INTEGER NOT NULL DEFAULT 0
      );
      CREATE TABLE paragraphs (
        id INTEGER PRIMARY KEY,
        doc_id INTEGER NOT NULL REFERENCES docs(id),
        project_code TEXT NOT NULL, institute TEXT NOT NULL, item TEXT NOT NULL,
        section TEXT NOT NULL, seq INTEGER NOT NULL, row_key TEXT NOT NULL,
        text TEXT NOT NULL, is_heading INTEGER NOT NULL DEFAULT 0
      );
      CREATE INDEX idx_para_item_proj ON paragraphs(item, project_code);
      CREATE INDEX idx_para_rowkey ON paragraphs(item, row_key);
    """)

    stats = {"ok": 0, "err": 0, "skip": 0, "paras": 0}
    doc_count = {}
    item_docs = {}
    for d in data["docs"]:
        if not d.get("ok"):
            stats["err"] += 1
            continue
        rel = d["rel"]
        filename = rel.replace("\\", "/").split("/")[-1]
        if "待删除" in filename or "可删除" in filename or "记录模版" in filename:
            stats["skip"] += 1
            continue
        if not (d.get("paragraphs") or []):
            stats["skip"] += 1
            continue
        project = project_from_path(rel)
        is_platform = 0
        if not project:
            project = "PLATFORM"
            is_platform = 1
        institute = institute_from_path(rel)
        rows = split_document(d)
        body = [r for r in rows if not r[4]]
        if not body:
            stats["skip"] += 1
            continue
        cur = c.execute(
            "INSERT INTO docs(project_code,institute,rel_path,file_name,is_platform,para_count) VALUES(?,?,?,?,?,?)",
            (project, institute, rel, filename, is_platform, len(body)),
        )
        doc_id = cur.lastrowid
        doc_count[(project, institute)] = doc_count.get((project, institute), 0) + 1
        for item, section, seq, text, is_heading in rows:
            if item == "未分类":
                continue
            row_key = f"{section}|{seq:04d}"
            c.execute(
                "INSERT INTO paragraphs(doc_id,project_code,institute,item,section,seq,row_key,text,is_heading) "
                "VALUES(?,?,?,?,?,?,?,?,?)",
                (doc_id, project, institute, item, section, seq, row_key, text, int(is_heading)),
            )
            item_docs.setdefault(item, set()).add(project)
        stats["ok"] += 1
        stats["paras"] += len(body)

    for (project, institute), n in doc_count.items():
        c.execute("INSERT OR REPLACE INTO projects(code,institute,doc_count) VALUES(?,?,?)", (project, institute, n))
    for item in sorted(ITEM_ORDER, key=lambda x: ITEM_ORDER[x]):
        order = ITEM_ORDER[item]
        cnt = c.execute("SELECT COUNT(*) FROM paragraphs WHERE item=? AND is_heading=0", (item,)).fetchone()[0]
        c.execute(
            "INSERT OR REPLACE INTO items(name,sort_order,paragraph_count,project_count) VALUES(?,?,?,?)",
            (item, order, cnt, len(item_docs.get(item, ()))),
        )
    c.commit()
    c.close()
    print("stats", stats)

    c = sqlite3.connect(DB)
    print("\n--- projects ---", c.execute("SELECT COUNT(*) FROM projects").fetchone()[0])
    print("--- paragraphs ---", c.execute("SELECT COUNT(*) FROM paragraphs").fetchone()[0])
    print("--- items ---")
    for r in c.execute("SELECT name,paragraph_count,project_count FROM items ORDER BY sort_order"):
        print(f"  {r[0]:18s} paras={r[1]:6d} projects={r[2]:3d}")
    print("--- top item projects ---")
    for r in c.execute("SELECT code,institute,doc_count FROM projects ORDER BY doc_count DESC LIMIT 8"):
        print("  ", r)
    c.close()


if __name__ == "__main__":
    main()
