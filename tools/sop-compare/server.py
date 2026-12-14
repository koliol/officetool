# -*- coding: utf-8 -*-
"""Local REST API for SOP method comparison.

Endpoints:
  GET  /api/meta                -> institutes, items, category legend
  GET  /api/projects?institute= -> project list (with optional search q)
  POST /api/compare             -> {project_ids:[int], item_ids:[int], mode:'all'|'diff'}
  GET  /                        -> frontend page

Run: python server.py [--port 8765]
"""
import argparse
import json
import sqlite3
import sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import parse_qs, urlparse

BASE = Path(__file__).resolve().parent
DB = BASE / "data" / "sop.db"
DB_BODY = BASE / "data" / "sop_content.db"
WEB = BASE / "web"

MISSING_TEXT = "无SOP正文"

SECTION_ORDER = [
    "检验目的和原理", "检验目的", "目的和原理", "原理", "适用范围", "试剂", "试剂及材料",
    "仪器", "仪器、设备", "设备", "测定方法", "检测方法", "样品处理", "供试品处理",
    "系统适用性", "结果计算", "合格标准", "质量标准", "判定标准", "注意事项",
]


def body_conn():
    c = sqlite3.connect(DB_BODY)
    c.row_factory = sqlite3.Row
    return c

CATEGORY_LABELS = {
    "platform": "平台方法",
    "coded": "方法编号",
    "project_sop": "项目自有方法",
    "none": "无/不涉及",
    "other": "其他表述",
}

CATEGORY_COLORS = {
    "platform": "#0d9488",
    "coded": "#2563eb",
    "project_sop": "#7c3aed",
    "none": "#94a3b8",
    "other": "#d97706",
}


def conn():
    c = sqlite3.connect(DB)
    c.row_factory = sqlite3.Row
    return c


def api_meta(c):
    institutes = [dict(r) for r in c.execute("SELECT id,name FROM institutes ORDER BY id")]
    items = [dict(r) for r in c.execute("SELECT id,canonical_name FROM items ORDER BY sort_order")]
    return {
        "institutes": institutes,
        "items": items,
        "categories": [{"key": k, "label": v, "color": CATEGORY_COLORS[k]} for k, v in CATEGORY_LABELS.items()],
    }


def api_projects(c, qs):
    institute = qs.get("institute", [""])[0]
    q = qs.get("q", [""])[0].strip()
    sql = """SELECT p.id,p.code,p.leader,p.owner,p.transfer_status,p.transfer_date,
                    i.name AS institute_name, COUNT(m.id) AS method_count
             FROM projects p JOIN institutes i ON i.id=p.institute_id
             LEFT JOIN methods m ON m.project_id=p.id
             WHERE 1=1"""
    args = []
    if institute:
        sql += " AND i.name=?"
        args.append(institute)
    if q:
        sql += " AND (p.code LIKE ? OR p.leader LIKE ?)"
        args += [f"%{q}%", f"%{q}%"]
    sql += " GROUP BY p.id ORDER BY i.id, p.code"
    return {"projects": [dict(r) for r in c.execute(sql, args)]}


def api_group(c, payload):
    """Group selected projects by their method value for a single inspection item.

    Same method value -> one row (projects merged); different values -> separate rows.
    Projects with no method (none) are included as an explicit group.
    """
    pids = [int(x) for x in payload.get("project_ids", []) if str(x).isdigit()]
    item_ids = [int(x) for x in payload.get("item_ids", []) if str(x).isdigit()]
    if not pids or not item_ids:
        return {"error": "project_ids and item_ids are required"}
    iid = item_ids[0]

    ph = ",".join("?" * len(pids))
    projects = [
        dict(r)
        for r in c.execute(
            f"""SELECT p.id,p.code,i.name AS institute_name,p.leader,p.transfer_status
                FROM projects p JOIN institutes i ON i.id=p.institute_id
                WHERE p.id IN ({ph})""",
            pids,
        )
    ]
    order = {p["id"]: idx for idx, p in enumerate(projects)}
    projects.sort(key=lambda p: order[p["id"]])

    rows = c.execute(
        f"""SELECT m.project_id,m.raw_value,m.category,m.method_key,m.note
            FROM methods m WHERE m.project_id IN ({ph}) AND m.item_id=?""",
        pids + [iid],
    ).fetchall()
    by_project = {r["project_id"]: dict(r) for r in rows}

    item = c.execute("SELECT id,canonical_name FROM items WHERE id=?", (iid,)).fetchone()
    if not item:
        return {"error": "item not found"}

    def group_key_of(m):
        if not m:
            return ("none", "无 / 不涉及")
        cat = m["category"]
        raw = (m["raw_value"] or "").strip()
        if cat == "none":
            return ("none", "无 / 不涉及")
        if cat == "coded":
            code = m["method_key"].split("|")[0] or raw
            return ("coded:" + code, code)
        if cat == "platform":
            return ("platform:" + m["method_key"], m["raw_value"] or "平台方法")
        if cat == "project_sop":
            return ("project_sop:" + raw, raw)
        return ("other:" + raw, raw)

    groups = {}
    for p in projects:
        m = by_project.get(p["id"])
        gkey, display = group_key_of(m)
        cat = m["category"] if m else "none"
        if gkey not in groups:
            groups[gkey] = {
                "group_key": gkey,
                "display": display,
                "category": cat,
                "category_label": CATEGORY_LABELS.get(cat, "未知"),
                "raw_variants": [],
                "projects": [],
            }
        g = groups[gkey]
        raw = (m["raw_value"] if m else "").strip()
        if raw and raw not in g["raw_variants"]:
            g["raw_variants"].append(raw)
        g["projects"].append(
            {
                "id": p["id"],
                "code": p["code"],
                "institute_name": p["institute_name"],
                "leader": p["leader"],
                "transfer_status": p["transfer_status"],
                "note": (m["note"] if m else ""),
            }
        )

    result = sorted(
        groups.values(),
        key=lambda g: (-len(g["projects"]), g["category"], g["display"]),
    )
    return {
        "item": {"id": item["id"], "name": item["canonical_name"]},
        "projects": projects,
        "groups": result,
        "stats": {
            "project_count": len(projects),
            "group_count": len(result),
            "diff_groups": len(result) if len(result) > 1 else 0,
        },
    }


def api_compare(c, payload):
    pids = [int(x) for x in payload.get("project_ids", []) if str(x).isdigit()]
    iids = [int(x) for x in payload.get("item_ids", []) if str(x).isdigit()]
    if not pids or not iids:
        return {"error": "project_ids and item_ids are required"}

    ph = ",".join("?" * len(pids))
    ih = ",".join("?" * len(iids))
    projects = [
        dict(r)
        for r in c.execute(
            f"""SELECT p.id,p.code,i.name AS institute_name,p.leader,p.transfer_status
                FROM projects p JOIN institutes i ON i.id=p.institute_id
                WHERE p.id IN ({ph})""",
            pids,
        )
    ]
    order = {p["id"]: idx for idx, p in enumerate(projects)}
    projects.sort(key=lambda p: order[p["id"]])

    rows = c.execute(
        f"""SELECT m.project_id,m.item_id,m.raw_value,m.category,m.method_key,m.note
            FROM methods m WHERE m.project_id IN ({ph}) AND m.item_id IN ({ih})""",
        pids + iids,
    ).fetchall()
    lookup = {(r["project_id"], r["item_id"]): dict(r) for r in rows}

    result = []
    for item in c.execute(
        f"SELECT id,canonical_name FROM items WHERE id IN ({ih}) ORDER BY sort_order", iids
    ):
        cells = []
        for p in projects:
            m = lookup.get((p["id"], item["id"]))
            cells.append(
                {
                    "project_id": p["id"],
                    "project_code": p["code"],
                    "raw": m["raw_value"] if m else "",
                    "category": m["category"] if m else "none",
                    "category_label": CATEGORY_LABELS.get(m["category"] if m else "none", "未知"),
                    "method_key": m["method_key"] if m else "",
                    "note": m["note"] if m else "",
                }
            )

        non_none = [x for x in cells if x["category"] != "none"]
        cats = {x["category"] for x in non_none}
        keys = {x["method_key"] for x in non_none if x["method_key"]}
        raws = {x["raw"] for x in non_none}

        if not non_none:
            verdict, summary = "same", "所有项目均为无/不涉及"
        elif len(non_none) < len(cells):
            # some projects have a method, others do not -> coverage mismatch
            absent = [c["project_code"] for c in cells if c["category"] == "none"]
            verdict, summary = "diff", f"方法覆盖不一致：{', '.join(absent)} 无此项方法"
        elif len(cats) == 1 and len(keys) == 1 and len(raws) == 1:
            verdict, summary = "same", "所有项目方法完全一致"
        elif len(cats) == 1 and len(keys) == 1 and len(raws) > 1:
            verdict, summary = "same", "方法类别一致（编号相同，备注表述略有差异）"
        elif len(cats) == 1 and len(keys) > 1:
            verdict, summary = "diff", "方法类别一致但编号/具体方法不同"
        else:
            verdict, summary = "diff", "方法类别不同（存在平台方法、自有方法或编号混用）"

        result.append(
            {
                "item_id": item["id"],
                "item_name": item["canonical_name"],
                "verdict": verdict,
                "summary": summary,
                "coverage": f"{len(non_none)}/{len(projects)}",
                "categories": sorted(cats),
                "cells": cells,
            }
        )

    if payload.get("mode") == "diff":
        result = [r for r in result if r["verdict"] == "diff"]

    same = sum(1 for r in result if r["verdict"] == "same")
    diff = sum(1 for r in result if r["verdict"] == "diff")
    return {
        "projects": projects,
        "rows": result,
        "stats": {"total": same + diff, "same": same, "diff": diff},
    }


def api_body_meta(c):
    """Metadata for the body-text comparison view."""
    items = [dict(r) for r in c.execute(
        "SELECT name,sort_order,paragraph_count,project_count FROM items ORDER BY sort_order"
    )]
    projects = [dict(r) for r in c.execute(
        """SELECT p.code,p.institute,p.doc_count,
                  (SELECT COUNT(DISTINCT item) FROM paragraphs x WHERE x.project_code=p.code) AS item_count
           FROM projects p ORDER BY p.institute,p.code"""
    )]
    return {"items": items, "projects": projects, "missing_text": MISSING_TEXT}


def section_sort_key(section):
    s = section or ""
    for i, w in enumerate(SECTION_ORDER):
        if s == w or s.startswith(w):
            return (0, i, s)
    return (1, 99, s)


def api_body_compare(c, payload):
    """Paragraph-level comparison for one item across selected projects.

    Rows are aligned by (section, seq). Adjacent projects sharing identical
    paragraph text are merged into one cell. Missing paragraphs are explicit.
    Method codes are never used here -- only the paragraph text.
    """
    item = (payload.get("item") or "").strip()
    codes = [str(x).strip().upper() for x in payload.get("projects", []) if str(x).strip()]
    if not item or not codes:
        return {"error": "item and projects are required"}

    proj_rows = [dict(r) for r in c.execute(
        "SELECT code,institute,doc_count FROM projects WHERE code IN (%s)" % ",".join("?" * len(codes)),
        codes,
    )]
    pmap = {p["code"]: p for p in proj_rows}
    projects = []
    for code in codes:
        p = pmap.get(code)
        if not p:
            p = {"code": code, "institute": "未知", "doc_count": 0}
        projects.append(p)

    ph = ",".join("?" * len(codes))
    paras = c.execute(
        f"""SELECT project_code,section,seq,row_key,text,is_heading
            FROM paragraphs WHERE item=? AND project_code IN ({ph})""",
        [item] + codes,
    ).fetchall()

    # cellmap contains exact text per (project, row_key); used for ordering too
    per_project = {}
    for r in paras:
        per_project.setdefault(r["project_code"], set()).add(r["text"])
    code_list = [p["code"] for p in projects]
    if len(code_list) > 1:
        def jaccard(a, b):
            u = len(a | b)
            return len(a & b) / u if u else 0.0
        order = [code_list[0]]
        rest = code_list[1:]
        while rest:
            nxt = max(rest, key=lambda x: max(jaccard(per_project.get(x, set()), per_project.get(y, set())) for y in order))
            order.append(nxt)
            rest.remove(nxt)
        pmap2 = {p["code"]: p for p in projects}
        projects = [pmap2[code] for code in order]

    # (project, row_key) -> list of texts (a project may have several docs/sources)
    cellmap = {}
    sections = {}
    for r in paras:
        key = (r["project_code"], r["row_key"])
        cellmap.setdefault(key, []).append(r["text"])
        parts = r["row_key"].split("|", 1)
        sec = parts[0]
        sections[sec] = True

    # order rows by section then seq; include only rows present in >=1 selected project
    rowkeys = sorted(
        {r["row_key"] for r in paras},
        key=lambda k: (section_sort_key(k.split("|", 1)[0]), int(k.split("|", 1)[1])),
    )

    rows = []
    for rk in rowkeys:
        sec, seq_s = rk.split("|", 1)
        seq = int(seq_s)
        values = []
        for p in projects:
            texts = cellmap.get((p["code"], rk), [])
            # deduplicate identical texts from multiple source docs for the same project
            uniq = []
            for t in texts:
                if t not in uniq:
                    uniq.append(t)
            values.append(uniq)

        # flatten to one displayed value per project; join rare multi-source variants
        display = [" / ".join(v) if v else MISSING_TEXT for v in values]
        present = [d for d in display if d != MISSING_TEXT]
        # a row is "same" only when every project has the same value, including
        # the case where all projects are uniformly missing.
        if not present:
            all_same = True
        else:
            all_same = len(set(present)) == 1 and len(present) == len(projects)

        # merge adjacent projects with identical displayed text, in selection order
        cells = []
        i = 0
        while i < len(projects):
            j = i + 1
            while j < len(projects) and display[j] == display[i]:
                j += 1
            members = projects[i:j]
            cells.append({
                "text": display[i],
                "span": j - i,
                "missing": display[i] == MISSING_TEXT,
                "projects": [m["code"] for m in members],
                "institutes": sorted({m["institute"] for m in members}),
            })
            i = j

        rows.append({
            "row_key": rk,
            "section": sec,
            "seq": seq,
            "all_same": all_same,
            "present_count": len(present),
            "cells": cells,
        })

    same = sum(1 for r in rows if r["all_same"])
    diff = len(rows) - same
    return {
        "item": item,
        "projects": projects,
        "rows": rows,
        "stats": {
            "row_count": len(rows),
            "same": same,
            "diff": diff,
            "project_count": len(projects),
        },
    }


class Handler(BaseHTTPRequestHandler):
    def log_message(self, fmt, *args):
        pass  # keep console clean

    def send_json(self, obj, status=200):
        body = json.dumps(obj, ensure_ascii=False).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Access-Control-Allow-Origin", "*")
        self.end_headers()
        self.wfile.write(body)

    def send_html(self, name):
        path = WEB / name
        if not path.exists():
            self.send_error(404)
            return
        body = path.read_bytes()
        self.send_response(200)
        self.send_header("Content-Type", "text/html; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        u = urlparse(self.path)
        qs = parse_qs(u.query)
        c = conn()
        try:
            if u.path == "/api/meta":
                self.send_json(api_meta(c))
            elif u.path == "/api/projects":
                self.send_json(api_projects(c, qs))
            elif u.path == "/api/body/meta":
                bc = body_conn()
                try:
                    self.send_json(api_body_meta(bc))
                finally:
                    bc.close()
            elif u.path in ("/", "/index.html"):
                self.send_html("index.html")
            else:
                self.send_json({"error": "not found"}, 404)
        finally:
            c.close()

    def do_POST(self):
        u = urlparse(self.path)
        if u.path not in ("/api/compare", "/api/group", "/api/body/compare"):
            self.send_json({"error": "not found"}, 404)
            return
        length = int(self.headers.get("Content-Length", 0))
        try:
            payload = json.loads(self.rfile.read(length).decode("utf-8"))
        except Exception as e:
            self.send_json({"error": f"invalid JSON: {e}"}, 400)
            return
        if u.path == "/api/body/compare":
            bc = body_conn()
            try:
                self.send_json(api_body_compare(bc, payload))
            finally:
                bc.close()
            return
        c = conn()
        try:
            if u.path == "/api/group":
                self.send_json(api_group(c, payload))
            else:
                self.send_json(api_compare(c, payload))
        finally:
            c.close()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--port", type=int, default=8765)
    args = ap.parse_args()
    if not DB.exists() or not DB_BODY.exists():
        print(f"ERROR: database not found: {DB} / {DB_BODY}", file=sys.stderr)
        sys.exit(1)
    srv = ThreadingHTTPServer(("127.0.0.1", args.port), Handler)
    print(f"SOP comparison API + UI: http://127.0.0.1:{args.port}/")
    try:
        srv.serve_forever()
    except KeyboardInterrupt:
        print("\nstopped")
        srv.shutdown()


if __name__ == "__main__":
    main()
