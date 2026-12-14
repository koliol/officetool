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
WEB = BASE / "web"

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
            elif u.path in ("/", "/index.html"):
                self.send_html("index.html")
            else:
                self.send_json({"error": "not found"}, 404)
        finally:
            c.close()

    def do_POST(self):
        u = urlparse(self.path)
        if u.path != "/api/compare":
            self.send_json({"error": "not found"}, 404)
            return
        length = int(self.headers.get("Content-Length", 0))
        try:
            payload = json.loads(self.rfile.read(length).decode("utf-8"))
        except Exception as e:
            self.send_json({"error": f"invalid JSON: {e}"}, 400)
            return
        c = conn()
        try:
            self.send_json(api_compare(c, payload))
        finally:
            c.close()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--port", type=int, default=8765)
    args = ap.parse_args()
    if not DB.exists():
        print(f"ERROR: database not found: {DB}", file=sys.stderr)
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
