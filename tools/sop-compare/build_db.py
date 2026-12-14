# -*- coding: utf-8 -*-
"""Build SQLite database from raw_export.json (COM-exported, DLP-decrypted).

Usage: python build_db.py
Output: data/sop.db
"""
import json
import re
import sqlite3
from pathlib import Path

BASE = Path(__file__).resolve().parent
RAW = BASE / "data" / "raw_export.json"
DB = BASE / "data" / "sop.db"

# Canonical inspection item names across both institutes.
# Values: canonical name -> set of accepted source aliases
ITEM_ALIASES = {
    "外观": {"外观"},
    "pH": {"pH", "PH"},
    "水分": {"水分"},
    "渗透压": {"渗透压"},
    "可见异物": {"可见异物"},
    "不溶性微粒": {"不溶性微粒"},
    "蛋白质含量": {"蛋白质含量"},
    "Gross content": {"Gross content"},
    "装量/装量差异": {"装量", "装量/装量差异"},
    "含量均匀度": {"含量均匀度"},
    "HCP": {"HCP"},
    "DNA": {"DNA"},
    "支原体": {"支原体"},
    "内毒素": {"内毒素"},
    "ProA": {"ProA"},
    "IgF/Carryover": {"IgF、Carryover", "IgF/Carryover"},
    "糖型": {"糖型"},
    "唾液酸含量": {"唾液酸含量"},
    "表达量": {"表达量"},
}
ALIAS_TO_CANON = {a: c for c, aliases in ITEM_ALIASES.items() for a in aliases}

# Values that mean "not applicable / none" -> no real SOP method
NONE_VALUES = {
    "", "-", "/", "无", "暂无", "暂不转至平台", "现阶段不涉及", "不涉及", "N/A", "NA", "不确定", "未知"
}

MET_RE = re.compile(r"\b(MET[A-Za-z0-9\-]+)", re.I)


def project_code(s: str) -> bool:
    """Heuristic: does this cell look like a project code?"""
    s = (s or "").strip()
    return bool(re.match(r"^(QL|PSB)", s, re.I)) and any(ch.isdigit() for ch in s)


def classify(raw: str) -> tuple:
    """Return (category, method_key, display_note).

    category in {platform, project_sop, coded, none, other}
    method_key is a normalized token used for equality comparison.
    """
    t = (raw or "").strip()
    if not t:
        return "none", "", ""
    compact = t.replace(" ", "")
    if compact in {c.replace(" ", "") for c in NONE_VALUES}:
        return "none", "", ""

    # "现阶段不涉及，定色系之后转移" / "暂无，升级后有" etc. -> none
    if any(k in compact for k in ("现阶段不涉及", "暂不转至平台", "暂无")):
        return "none", "", ""

    mets = MET_RE.findall(t)
    code = mets[0] if mets else ""

    # Platform method: explicit wording (一所 "平台方法", 二所 "平台 外观测定方法")
    if compact.startswith("平台方法") or compact.startswith("平台") or "平台方法" in compact:
        # e.g. "平台方法：应小于0.20EU/mg蛋白质" -> platform with note
        note = ""
        m = re.search(r"[:：]\s*(.+)$", t)
        if m:
            note = m.group(1).strip()
        return "platform", "PLATFORM" + ("|" + note if note else ""), note

    if "非平台方法" in compact:
        return "project_sop", "NON_PLATFORM", "非平台方法"

    # Project-owned SOP described with "项目 ... 方法" or "<项目号>-<检项>检测方法"
    if ("项目" in t or re.search(r"^QL\S*[- ]", t, re.I)) and (
        "方法" in t or "测定" in t or "检测" in t
    ):
        key = "PROJECT_SOP"
        if code:
            key += "|" + code.upper()
        return "project_sop", key, ""

    if code:
        return "coded", code.upper(), ""

    return "other", t, ""


def main():
    data = json.loads(RAW.read_text(encoding="utf-8"))
    DB.unlink(missing_ok=True)
    con = sqlite3.connect(DB)
    cur = con.cursor()
    cur.executescript(
        """
        PRAGMA journal_mode=WAL;
        CREATE TABLE institutes (
            id INTEGER PRIMARY KEY, name TEXT UNIQUE NOT NULL
        );
        CREATE TABLE projects (
            id INTEGER PRIMARY KEY,
            institute_id INTEGER NOT NULL REFERENCES institutes(id),
            code TEXT NOT NULL,
            leader TEXT NOT NULL DEFAULT '',
            owner TEXT NOT NULL DEFAULT '',
            transfer_status TEXT NOT NULL DEFAULT '',
            transfer_date TEXT NOT NULL DEFAULT '',
            source_sheet TEXT NOT NULL DEFAULT '',
            source_row INTEGER NOT NULL DEFAULT 0,
            UNIQUE(institute_id, code)
        );
        CREATE TABLE items (
            id INTEGER PRIMARY KEY, canonical_name TEXT UNIQUE NOT NULL, sort_order INTEGER NOT NULL
        );
        CREATE TABLE methods (
            id INTEGER PRIMARY KEY,
            project_id INTEGER NOT NULL REFERENCES projects(id),
            item_id INTEGER NOT NULL REFERENCES items(id),
            raw_value TEXT NOT NULL DEFAULT '',
            category TEXT NOT NULL DEFAULT 'none',
            method_key TEXT NOT NULL DEFAULT '',
            note TEXT NOT NULL DEFAULT '',
            UNIQUE(project_id, item_id)
        );
        CREATE INDEX idx_methods_item ON methods(item_id);
        CREATE INDEX idx_methods_project ON methods(project_id);
        """
    )

    # institutes
    for inst in ("一所", "二所"):
        cur.execute("INSERT INTO institutes(name) VALUES(?)", (inst,))
    inst_id = {r[1]: r[0] for r in cur.execute("SELECT id,name FROM institutes")}

    # items
    for order, name in enumerate(ITEM_ALIASES.keys()):
        cur.execute("INSERT INTO items(canonical_name,sort_order) VALUES(?,?)", (name, order))
    item_id = {r[1]: r[0] for r in cur.execute("SELECT id,canonical_name FROM items")}

    stats = {"projects": 0, "methods": 0, "skipped_rows": 0}

    for src in data["sources"]:
        institute = src["institute"]
        iid = inst_id[institute]
        is_yisuo = institute == "一所"

        for sheet in src["sheets"]:
            rows = sheet["rows"]
            if not rows:
                continue
            sname = sheet["name"]
            # Header row: 一所 Sheet1 row index 1 (0-based); 二所 Sheet1 row index 1
            header_idx = 1 if sname == "Sheet1" else None
            if header_idx is None or header_idx >= len(rows):
                continue
            header = rows[header_idx]
            col_item = {}
            for ci, cell in enumerate(header):
                canon = ALIAS_TO_CANON.get((cell or "").strip())
                if canon:
                    col_item[ci] = item_id[canon]

            if not col_item:
                continue

            if is_yisuo:
                leader_col, owner_col, code_col, status_col, date_col = 0, 1, 2, 3, 4
            else:
                leader_col, owner_col, code_col, status_col, date_col = 1, 0, 2, 3, 4

            for ri in range(header_idx + 1, len(rows)):
                row = rows[ri]
                code = (row[code_col] if len(row) > code_col else "").strip()
                if not project_code(code):
                    stats["skipped_rows"] += 1
                    continue

                status = (row[status_col] if len(row) > status_col else "").strip()
                date = (row[date_col] if len(row) > date_col else "").strip()
                leader = (row[leader_col] if len(row) > leader_col else "").strip()
                owner = (row[owner_col] if len(row) > owner_col else "").strip()
                # 一所 OWNER column holds "一所"; keep it as owner anyway for fidelity
                cur.execute(
                    """INSERT OR IGNORE INTO projects
                       (institute_id,code,leader,owner,transfer_status,transfer_date,source_sheet,source_row)
                       VALUES(?,?,?,?,?,?,?,?)""",
                    (iid, code, leader, owner, status, date, sname, ri + 1),
                )
                pid = cur.execute(
                    "SELECT id FROM projects WHERE institute_id=? AND code=?", (iid, code)
                ).fetchone()[0]
                stats["projects"] += 1

                for ci, iid_item in col_item.items():
                    raw = (row[ci] if len(row) > ci else "").strip()
                    cat, key, note = classify(raw)
                    cur.execute(
                        """INSERT OR REPLACE INTO methods
                           (project_id,item_id,raw_value,category,method_key,note)
                           VALUES(?,?,?,?,?,?)""",
                        (pid, iid_item, raw, cat, key, note),
                    )
                    stats["methods"] += 1

    con.commit()

    # supplementary extinction coefficients from 一所 Sheet1 (2)
    # stored in a separate table keyed by project code
    cur.execute(
        """CREATE TABLE protein_details (
            id INTEGER PRIMARY KEY,
            project_id INTEGER NOT NULL REFERENCES projects(id),
            extinction TEXT NOT NULL DEFAULT '',
            note TEXT NOT NULL DEFAULT '',
            UNIQUE(project_id)
        )"""
    )
    for src in data["sources"]:
        if src["institute"] != "一所":
            continue
        for sheet in src["sheets"]:
            if sheet["name"] != "Sheet1 (2)":
                continue
            rows = sheet["rows"]
            if len(rows) < 4:
                continue
            for ri in range(3, len(rows)):
                row = rows[ri]
                code = (row[2] if len(row) > 2 else "").strip()
                if not project_code(code):
                    continue
                pid = cur.execute(
                    "SELECT id FROM projects WHERE institute_id=? AND code=?", (inst_id["一所"], code)
                ).fetchone()
                if not pid:
                    continue
                cur.execute(
                    "INSERT OR REPLACE INTO protein_details(project_id,extinction,note) VALUES(?,?,?)",
                    (
                        pid[0],
                        (row[3] if len(row) > 3 else "").strip(),
                        (row[4] if len(row) > 4 else "").strip(),
                    ),
                )
    con.commit()

    # Verify counts and print summary
    for table in ("institutes", "projects", "items", "methods", "protein_details"):
        n = cur.execute(f"SELECT COUNT(*) FROM {table}").fetchone()[0]
        print(f"{table}: {n}")
    print("stats:", stats)

    con.close()


if __name__ == "__main__":
    main()
