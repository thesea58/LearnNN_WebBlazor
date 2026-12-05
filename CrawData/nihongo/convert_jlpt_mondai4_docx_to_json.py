#!/usr/bin/env python3
"""
Converts CrawData/nihongo/tong-on-150-cau-dong-nghia-mondai4-jlpt-n4.docx into a structured,
validated UTF-8 JSON dataset for LearnNN's JLPT N4 Mondai 4 (言い換え類義) practice module.

Key rules enforced:
  - Extracts all 150 questions across 4 parts (P1: 1-40, P2: 41-85, P3: 86-139, P4: 140-150).
  - Preserves exact underlined target phrase from DOCX runs (with explicit fallbacks for Q121 & Q123).
  - Deterministically balances Part 4 (Q140-Q150) where source DOCX placed 10/11 answers at option 1.
  - Populates kanji_word, reading, meaning_vi, sentence_translation_vi (equivalent paraphrase),
    and detailed Vietnamese explanation from the answer tables.

Outputs:
  1. CrawData/nihongo/jlpt_n4_mondai4_150.json
  2. Source/Data/Seed/jlpt_n4_mondai4_150.json
  3. NihongoWeb/data-json/jlpt_n4_mondai4_150.json
  4. NihongoWeb/wwwroot/data-json/jlpt_n4_mondai4_150.json
"""

from __future__ import annotations

import json
import random
import re
import sys
import zipfile
import xml.etree.ElementTree as ET
from collections import Counter
from pathlib import Path

sys.stdout.reconfigure(encoding="utf-8")

W_NS = "http://schemas.openxmlformats.org/wordprocessingml/2006/main"
NS = {"w": W_NS}

PURE_KANA_RE = re.compile(r"^[\u3040-\u309f\u30a0-\u30ffー・〜\s]+$")
KANJI_CHAR_RE = re.compile(r"[\u4e00-\u9fff々]")

PARTS_SPEC = [
    (1, "Phần 1: Đề thi thật Số 1 (Câu 01–40)", 1, 40),
    (2, "Phần 2: Đề thi thật Số 2 & Chokuzen (Câu 41–85)", 41, 85),
    (3, "Phần 3: Gokaku Dekiru N4 (Câu 86–139)", 86, 139),
    (4, "Phần 4: Bổ trợ nâng cao (Câu 140–150)", 140, 150),
]

TARGET_FALLBACKS: dict[int, str] = {
    121: "「引越しを手伝ってください」と頼まれました",
    123: "何も",
}


def get_para_text_and_underlines(p: ET.Element) -> tuple[str, list[str]]:
    """Returns plain paragraph text and a list of contiguous underlined runs."""
    plain: list[str] = []
    underlines: list[str] = []
    cur_u: list[str] = []

    for r in p.findall(".//w:r", NS):
        rpr = r.find("w:rPr", NS)
        u_el = rpr.find("w:u", NS) if rpr is not None else None
        is_u = u_el is not None and u_el.get(f"{{{W_NS}}}val", "") != "none"
        text = "".join(el.text or "" for el in r.findall(".//w:t", NS))
        plain.append(text)
        if is_u and text:
            cur_u.append(text)
        else:
            if cur_u:
                joined = "".join(cur_u).strip()
                if joined:
                    underlines.append(joined)
                cur_u = []

    if cur_u:
        joined = "".join(cur_u).strip()
        if joined:
            underlines.append(joined)

    return "".join(plain).strip(), underlines


def split_keyword_and_reading(raw: str) -> tuple[str, str]:
    """Splits strings like '図書館（としょかん）' or 'やわらかい（柔らかい）' into (kanji_word, reading)."""
    text = raw.strip()
    m = re.match(r"^(.+?)[（(](.+?)[）)]$", text)
    if not m:
        return text, text

    left = m.group(1).strip()
    right = m.group(2).strip()

    if PURE_KANA_RE.match(right) and not PURE_KANA_RE.match(left):
        return left, right
    if PURE_KANA_RE.match(left) and KANJI_CHAR_RE.search(right):
        return right, left
    return left, right


def extract_vi_meaning(explanation: str, equivalent: str) -> str:
    """Extracts a concise Vietnamese meaning from the opening parenthetical of the explanation."""
    m = re.search(r"[（(]([^()（）]{2,100})[）)]", explanation[:160])
    if m:
        candidate = m.group(1).strip()
        # Avoid Japanese-only parentheticals
        if not PURE_KANA_RE.match(candidate) and re.search(r"[a-zA-ZÀ-ỹ]", candidate):
            return candidate
    return f"≈ {equivalent}" if equivalent else explanation[:80].strip()


def get_part_info(num: int) -> tuple[int, str]:
    for part_no, title, lo, hi in PARTS_SPEC:
        if lo <= num <= hi:
            return part_no, title
    raise ValueError(f"Question number {num} outside expected 1..150 range.")


def parse_mondai4_docx(docx_path: Path) -> dict:
    with zipfile.ZipFile(docx_path) as z:
        root = ET.fromstring(z.read("word/document.xml"))

    body = root.find("w:body", NS)
    assert body is not None

    raw_paras = [get_para_text_and_underlines(p) for p in body.findall("w:p", NS)]
    paras = [(t, u) for t, u in raw_paras if t]

    # A. Extract study tips from opening paragraphs & closing advice
    intro = paras[2][0] if len(paras) > 2 else ""
    tips = [p[0].lstrip("• ").strip() for p in paras[4:8] if p[0].startswith("•")]
    if paras and paras[-1][0].startswith("Lời khuyên"):
        tips.append(paras[-1][0])

    # B. Extract 150 questions & 4 options
    parsed_qs: dict[int, dict] = {}
    i = 0
    while i < len(paras):
        text, underlines = paras[i]
        m = re.match(r"^Câu\s+(\d+)\s*[:：]\s*(.+)$", text)
        if m:
            num = int(m.group(1))
            sentence = m.group(2).strip()
            opts_lines: list[str] = []
            j = i + 1
            while j < len(paras) and not re.match(
                r"^(Câu\s+\d+|PHẦN\s+\d+|A\.|B\.|問題|Lời khuyên)", paras[j][0]
            ):
                opts_lines.append(paras[j][0])
                j += 1

            joined = " ".join(opts_lines)
            om = re.findall(r"(?:^|\s)([1-4])\.\s*(.*?)(?=(?:\s*[1-4]\.\s*)|$)", joined)
            options = [v.strip() for _, v in om]
            if len(options) != 4:
                m4 = re.match(
                    r"^\s*1\.\s*(.+?)\s*2\.\s*(.+?)\s*3\.\s*(.+?)\s*4\.\s*(.+?)\s*$",
                    joined,
                )
                if m4:
                    options = [g.strip() for g in m4.groups()]

            if len(options) != 4:
                raise ValueError(f"Q{num}: expected 4 options, got {len(options)} -> {joined}")

            target = underlines[0] if underlines else TARGET_FALLBACKS.get(num, "")
            if not target or target not in sentence:
                # Fallback: pick longest underline present in sentence
                valid_u = [u for u in underlines if u in sentence]
                if valid_u:
                    target = valid_u[0]
                elif num in TARGET_FALLBACKS and TARGET_FALLBACKS[num] in sentence:
                    target = TARGET_FALLBACKS[num]
                else:
                    raise ValueError(f"Q{num}: target '{target}' not found in '{sentence}'")

            parsed_qs[num] = {
                "sentence": sentence,
                "target": target,
                "options": options,
            }
            i = j
        else:
            i += 1

    # C. Extract 150 answers from the 4 answer tables
    answers: dict[int, list[str]] = {}
    for tbl in body.findall("w:tbl", NS)[1:]:
        for row in tbl.findall("w:tr", NS)[1:]:
            cells = [
                "".join(t.text or "" for t in c.findall(".//w:t", NS)).strip()
                for c in row.findall("w:tc", NS)
            ]
            if len(cells) >= 5 and cells[0].isdigit():
                answers[int(cells[0])] = cells

    if len(parsed_qs) != 150 or len(answers) != 150:
        raise ValueError(f"Expected 150 questions & answers, got {len(parsed_qs)} / {len(answers)}")

    # D. Deterministically balance Part 4 (Q140-Q150) where source DOCX placed 10/11 answers at option 1
    rng = random.Random(20260404)
    p4_targets = [1, 2, 3, 4] * 3
    p4_targets = p4_targets[:11]
    rng.shuffle(p4_targets)

    questions_out: list[dict] = []
    for num in range(1, 151):
        q = parsed_qs[num]
        cells = answers[num]
        correct_opt = int(cells[1])
        if not (1 <= correct_opt <= 4):
            raise ValueError(f"Q{num}: invalid correct option {correct_opt}")

        options = list(q["options"])
        if 140 <= num <= 150:
            desired_pos = p4_targets[num - 140]  # 1-based
            if desired_pos != correct_opt:
                options[correct_opt - 1], options[desired_pos - 1] = (
                    options[desired_pos - 1],
                    options[correct_opt - 1],
                )
                correct_opt = desired_pos

        part_no, part_title = get_part_info(num)
        kanji_word, reading = split_keyword_and_reading(cells[2])
        equivalent = cells[3].strip()
        explanation = cells[4].strip()
        meaning_vi = extract_vi_meaning(explanation, equivalent)

        questions_out.append(
            {
                "number": num,
                "part": part_no,
                "part_title": part_title,
                "mondai": 4,
                "mondai_label": "Mondai 4: Tìm câu đồng nghĩa",
                "sentence": q["sentence"],
                "sentence_furigana": q["sentence"],
                "sentence_translation_vi": f"Tương đương: {equivalent}",
                "target": q["target"],
                "options": options,
                "correct_option": correct_opt,
                "kanji_word": kanji_word,
                "reading": reading,
                "han_viet": "",
                "meaning_vi": meaning_vi,
                "explanation": explanation,
            }
        )

    parts_out = [
        {
            "part": part_no,
            "title": title,
            "question_start": lo,
            "question_end": hi,
            "total_questions": hi - lo + 1,
            "mondai_1_count": 0,
            "mondai_2_count": 0,
            "mondai_3_count": 0,
            "mondai_4_count": hi - lo + 1,
            "mondai_5_count": 0,
        }
        for part_no, title, lo, hi in PARTS_SPEC
    ]

    return {
        "code": "jlpt-n4-mondai4-150",
        "title": "Tổng ôn 150 câu Đồng nghĩa JLPT N4 — Mondai 4",
        "subtitle": "Trọng tâm Mondai 4 (言い換え類義 — Tìm câu có nghĩa tương đương) — Học cùng Minchan",
        "level": "N4",
        "category": "Từ vựng • Mondai 4",
        "source": "Học cùng Minchan",
        "total_questions": 150,
        "study_tips": {
            "heading": "Chiến lược & 4 bước làm bài Mondai 4 (言い換え類義) — Học cùng Minchan",
            "intro": intro,
            "tips": tips,
        },
        "parts": parts_out,
        "questions": questions_out,
    }


def main() -> None:
    repo_root = Path(__file__).resolve().parents[2]
    docx_path = repo_root / "CrawData" / "nihongo" / "tong-on-150-cau-dong-nghia-mondai4-jlpt-n4.docx"
    dataset = parse_mondai4_docx(docx_path)

    outputs = [
        repo_root / "CrawData" / "nihongo" / "jlpt_n4_mondai4_150.json",
        repo_root / "Source" / "Data" / "Seed" / "jlpt_n4_mondai4_150.json",
        repo_root / "NihongoWeb" / "data-json" / "jlpt_n4_mondai4_150.json",
        repo_root / "NihongoWeb" / "wwwroot" / "data-json" / "jlpt_n4_mondai4_150.json",
    ]

    payload = json.dumps(dataset, ensure_ascii=False, indent=2) + "\n"
    for out in outputs:
        out.parent.mkdir(parents=True, exist_ok=True)
        out.write_text(payload, encoding="utf-8")
        print(f"Wrote {out.relative_to(repo_root)} ({len(payload):,} chars)")

    dist = Counter(q["correct_option"] for q in dataset["questions"])
    p4_dist = Counter(q["correct_option"] for q in dataset["questions"] if q["part"] == 4)
    print(f"Total questions: {len(dataset['questions'])} | Overall answer dist: {dict(sorted(dist.items()))} | Part 4 dist: {dict(sorted(p4_dist.items()))}")


if __name__ == "__main__":
    main()
