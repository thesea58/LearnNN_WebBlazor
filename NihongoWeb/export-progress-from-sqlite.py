#!/usr/bin/env python3
"""
Export ONLY lightweight Kanji & JLPT learning progress (~20-40 KB instead of 2 MB)
from the original Blazor Server SQLite DB (Source/LearnNN_VocabDB.db, read-only)
into NihongoWeb v2 compact progress backup JSON for instant mobile import.
"""

import json
import sqlite3
from datetime import datetime, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DB_PATH = ROOT / "Source" / "LearnNN_VocabDB.db"
OUT_PATH = Path(__file__).resolve().parent / "data-json" / "nihongoweb_progress_backup.json"


def to_iso(val):
    if val is None or val == "":
        return None
    s = str(val).strip().replace(" ", "T")
    if not s.endswith("Z") and "+" not in s[10:]:
        s += "Z"
    return s


def to_bool(val):
    if val is None:
        return None
    return bool(int(val))


def main():
    if not DB_PATH.exists():
        raise FileNotFoundError(f"SQLite database not found: {DB_PATH}")

    uri = f"file:{DB_PATH.as_posix()}?mode=ro"
    con = sqlite3.connect(uri, uri=True)
    con.row_factory = sqlite3.Row
    cur = con.cursor()

    # 1. Compact Kanji progress (only learned or practiced items)
    kanji_progress = []
    for r in cur.execute("""
        SELECT g.Name AS GroupName, k.Character, k.IsLearned, k.WriteCount, k.LearnedAt
        FROM KanjiItems k
        JOIN KanjiGroups g ON g.Id = k.KanjiGroupId
        WHERE k.IsLearned = 1 OR k.WriteCount > 0
        ORDER BY g.DisplayOrder, k.DisplayOrder, k.Id
    """):
        kanji_progress.append({
            "GroupName": r["GroupName"],
            "Character": r["Character"],
            "IsLearned": bool(r["IsLearned"]),
            "WriteCount": int(r["WriteCount"] or 0),
            "LearnedAt": to_iso(r["LearnedAt"]),
        })

    # 2. Compact JLPT question progress (only attempted or bookmarked questions)
    jlpt_progress = []
    for r in cur.execute("""
        SELECT s.Code AS SetCode, q.QuestionNumber, q.AttemptCount, q.CorrectCount,
               q.WrongCount, q.LastAnswerCorrect, q.IsBookmarked, q.LastAnsweredAt
        FROM JlptQuestions q
        JOIN JlptExamSets s ON s.Id = q.JlptExamSetId
        WHERE q.AttemptCount > 0 OR q.IsBookmarked = 1
        ORDER BY s.DisplayOrder, q.QuestionNumber
    """):
        jlpt_progress.append({
            "SetCode": r["SetCode"],
            "QuestionNumber": r["QuestionNumber"],
            "AttemptCount": int(r["AttemptCount"] or 0),
            "CorrectCount": int(r["CorrectCount"] or 0),
            "WrongCount": int(r["WrongCount"] or 0),
            "LastAnswerCorrect": to_bool(r["LastAnswerCorrect"]),
            "IsBookmarked": bool(r["IsBookmarked"]),
            "LastAnsweredAt": to_iso(r["LastAnsweredAt"]),
        })

    # 3. JLPT session history
    jlpt_sessions = []
    for r in cur.execute("""
        SELECT s.Code AS SetCode, p.Mode, p.ScopeLabel, p.TotalQuestions,
               p.CorrectAnswers, p.DurationSeconds, p.CompletedAt
        FROM JlptPracticeSessions p
        JOIN JlptExamSets s ON s.Id = p.JlptExamSetId
        ORDER BY p.Id
    """):
        jlpt_sessions.append({
            "SetCode": r["SetCode"],
            "Mode": r["Mode"],
            "ScopeLabel": r["ScopeLabel"],
            "TotalQuestions": r["TotalQuestions"],
            "CorrectAnswers": r["CorrectAnswers"],
            "DurationSeconds": r["DurationSeconds"],
            "CompletedAt": to_iso(r["CompletedAt"]) or datetime.now(timezone.utc).isoformat(),
        })

    backup = {
        "App": "NihongoWeb",
        "Version": 2,
        "ExportedAtUtc": datetime.now(timezone.utc).isoformat().replace("+00:00", "Z"),
        "KanjiProgress": kanji_progress,
        "JlptProgress": jlpt_progress,
        "JlptSessions": jlpt_sessions,
    }

    OUT_PATH.parent.mkdir(parents=True, exist_ok=True)
    text = json.dumps(backup, ensure_ascii=False, indent=2)
    OUT_PATH.write_text(text, encoding="utf-8")

    con.close()
    size_kb = round(len(text.encode("utf-8")) / 1024, 1)
    print(f"Exported compact v2 progress backup to: {OUT_PATH} ({size_kb} KB)")
    print(f"  KanjiProgress: {len(kanji_progress)} items ({sum(1 for k in kanji_progress if k['IsLearned'])} learned)")
    print(f"  JlptProgress : {len(jlpt_progress)} questions ({sum(1 for q in jlpt_progress if q['LastAnswerCorrect'] is True)} mastered)")
    print(f"  JlptSessions : {len(jlpt_sessions)} sessions")


if __name__ == "__main__":
    main()
