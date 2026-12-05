#!/usr/bin/env python3
"""
Converts CrawData/nihongo/tong-on-150-cau-cach-dung-tu-mondai5-jlpt-n4.docx into a structured,
validated UTF-8 JSON dataset for LearnNN's JLPT N4 Mondai 5 (用法) practice module.

Key rules enforced:
  - Extracts all 150 questions across 3 parts (P1: 1-50, P2: 51-100, P3: 101-150).
  - Deterministically balances Part 3 (Q101-Q150) where source DOCX placed 47/50 answers at option 1.
  - Populates kanji_word, reading, meaning_vi, sentence_translation_vi (Vietnamese translation of the
    correct sentence), and detailed trap analysis from the answer tables.

Outputs:
  1. CrawData/nihongo/jlpt_n4_mondai5_150.json
  2. Source/Data/Seed/jlpt_n4_mondai5_150.json
  3. NihongoWeb/data-json/jlpt_n4_mondai5_150.json
  4. NihongoWeb/wwwroot/data-json/jlpt_n4_mondai5_150.json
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
    (1, "Phần 1: Đề thi thật Số 1 (Câu 01–50)", 1, 50),
    (2, "Phần 2: Đề thi thật Số 2 & Gokaku Dekiru (Câu 51–100)", 51, 100),
    (3, "Phần 3: Gokaku Dekiru & Đề chọn lọc (Câu 101–150)", 101, 150),
]


def split_keyword_and_reading(raw: str) -> tuple[str, str]:
    """Splits strings like 'とちゅう（途中）' or '出席（しゅっせき）' into (kanji_word, reading)."""
    text = raw.strip()
    m = re.match(r"^(.+?)[（(](.+?)[）)]$", text)
    if not m:
        return text, text

    left = m.group(1).strip()
    right = m.group(2).strip()

    if PURE_KANA_RE.match(left) and KANJI_CHAR_RE.search(right):
        return right, left
    if PURE_KANA_RE.match(right) and not PURE_KANA_RE.match(left):
        return left, right
    return left, right


def extract_vi_meaning(explanation: str) -> str:
    """Extracts a concise Vietnamese meaning from the opening parenthetical of the explanation."""
    m = re.search(r"[（(]([^()（）]{2,120})[）)]", explanation[:180])
    if m:
        candidate = m.group(1).strip()
        if not PURE_KANA_RE.match(candidate) and re.search(r"[a-zA-ZÀ-ỹ]", candidate):
            return candidate
    first_sentence = explanation.split(".")[0].strip()
    return first_sentence[:100] if first_sentence else explanation[:100]


def get_part_info(num: int) -> tuple[int, str]:
    for part_no, title, lo, hi in PARTS_SPEC:
        if lo <= num <= hi:
            return part_no, title
    raise ValueError(f"Question number {num} outside expected 1..150 range.")


def parse_mondai5_docx(docx_path: Path) -> dict:
    with zipfile.ZipFile(docx_path) as z:
        root = ET.fromstring(z.read("word/document.xml"))

    body = root.find("w:body", NS)
    assert body is not None

    paras = [
        "".join(t.text or "" for t in p.findall(".//w:t", NS)).strip()
        for p in body.findall("w:p", NS)
    ]
    paras = [p for p in paras if p]

    # A. Extract study tips from opening paragraphs & closing advice
    intro = paras[2] if len(paras) > 2 else ""
    tips = [p for p in paras[4:7] if re.match(r"^[1-3]\.\s+", p)]
    if paras and paras[-1].startswith("Chúc mừng"):
        tips.append(paras[-1])

    # B. Extract 150 questions & 4 full-sentence options
    parsed_qs: dict[int, dict] = {}
    i = 0
    while i < len(paras):
        text = paras[i]
        m = re.match(r"^Câu\s+(\d+)\s*[:：]\s*(.+)$", text)
        if m:
            num = int(m.group(1))
            prompt = m.group(2).strip()
            inner_m = re.match(r"^【\s*(.+?)\s*】$", prompt)
            target = inner_m.group(1).strip() if inner_m else prompt
            sentence = f"【 {target} 】"

            options: list[str] = []
            j = i + 1
            while j < len(paras) and not re.match(
                r"^(Câu\s+\d+|PHẦN\s+\d+|A\.|B\.|問題|Lời khuyên|Chúc mừng)", paras[j]
            ):
                om = re.match(r"^([1-4])\.\s*(.+)$", paras[j])
                if om:
                    options.append(om.group(2).strip())
                j += 1

            if len(options) != 4:
                raise ValueError(f"Q{num}: expected 4 options, got {len(options)}")

            parsed_qs[num] = {
                "sentence": sentence,
                "target": target,
                "options": options,
            }
            i = j
        else:
            i += 1

    # C. Extract 150 answers from the 3 answer tables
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

    # D. Deterministically balance Part 3 (Q101-Q150) where source DOCX placed 47/50 answers at option 1
    rng = random.Random(20260505)
    p3_targets = [1, 2, 3, 4] * 13
    p3_targets = p3_targets[:50]
    rng.shuffle(p3_targets)

    questions_out: list[dict] = []
    for num in range(1, 151):
        q = parsed_qs[num]
        cells = answers[num]
        correct_opt = int(cells[1])
        if not (1 <= correct_opt <= 4):
            raise ValueError(f"Q{num}: invalid correct option {correct_opt}")

        options = list(q["options"])
        if 101 <= num <= 150:
            desired_pos = p3_targets[num - 101]  # 1-based
            if desired_pos != correct_opt:
                options[correct_opt - 1], options[desired_pos - 1] = (
                    options[desired_pos - 1],
                    options[correct_opt - 1],
                )
                correct_opt = desired_pos

        part_no, part_title = get_part_info(num)
        kanji_word, reading = split_keyword_and_reading(cells[2])
        sentence_translation_vi = cells[3].strip()
        explanation = cells[4].strip()
        meaning_vi = extract_vi_meaning(explanation)

        questions_out.append(
            {
                "number": num,
                "part": part_no,
                "part_title": part_title,
                "mondai": 5,
                "mondai_label": "Mondai 5: Cách dùng từ",
                "sentence": q["sentence"],
                "sentence_furigana": q["sentence"],
                "sentence_translation_vi": sentence_translation_vi,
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
            "mondai_4_count": 0,
            "mondai_5_count": hi - lo + 1,
        }
        for part_no, title, lo, hi in PARTS_SPEC
    ]

    return {
        "code": "jlpt-n4-mondai5-150",
        "title": "Tổng ôn 150 câu Cách dùng từ JLPT N4 — Mondai 5",
        "subtitle": "Trọng tâm Mondai 5 (用法 — Chọn câu dùng từ đúng ngữ cảnh & collocations) — Học cùng Minchan",
        "level": "N4",
        "category": "Từ vựng • Mondai 5",
        "source": "Học cùng Minchan",
        "total_questions": 150,
        "study_tips": {
            "heading": "Chiến lược & 3 bước giải nhanh Mondai 5 (用法) — Học cùng Minchan",
            "intro": intro,
            "tips": tips,
        },
        "parts": parts_out,
        "questions": questions_out,
    }


def main() -> None:
    repo_root = Path(__file__).resolve().parents[2]
    docx_path = repo_root / "CrawData" / "nihongo" / "tong-on-150-cau-cach-dung-tu-mondai5-jlpt-n4.docx"
    dataset = parse_mondai5_docx(docx_path)

    outputs = [
        repo_root / "CrawData" / "nihongo" / "jlpt_n4_mondai5_150.json",
        repo_root / "Source" / "Data" / "Seed" / "jlpt_n4_mondai5_150.json",
        repo_root / "NihongoWeb" / "data-json" / "jlpt_n4_mondai5_150.json",
        repo_root / "NihongoWeb" / "wwwroot" / "data-json" / "jlpt_n4_mondai5_150.json",
    ]

    payload = json.dumps(dataset, ensure_ascii=False, indent=2) + "\n"
    for out in outputs:
        out.parent.mkdir(parents=True, exist_ok=True)
        out.write_text(payload, encoding="utf-8")
        print(f"Wrote {out.relative_to(repo_root)} ({len(payload):,} chars)")

    dist = Counter(q["correct_option"] for q in dataset["questions"])
    p3_dist = Counter(q["correct_option"] for q in dataset["questions"] if q["part"] == 3)
    print(f"Total questions: {len(dataset['questions'])} | Overall answer dist: {dict(sorted(dist.items()))} | Part 3 dist: {dict(sorted(p3_dist.items()))}")


if __name__ == "__main__":
    main()
