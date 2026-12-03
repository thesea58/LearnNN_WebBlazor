"""Analyze new Kanji and vocabulary in CrawData/nihongo/vocab_n4.json against
Source/Data/Seed/kanji_n4.json, merge vocabulary into On/Kun readings for existing
Kanji, and append enriched entries for newly discovered Kanji.
"""

from __future__ import annotations

import argparse
import copy
import json
import os
import re
import sys
from collections import defaultdict
from pathlib import Path

KANJI_RE = re.compile(r"[\u4e00-\u9faf\u3400-\u4dbf]")

# A. Normalize crawl anomalies in vocab_n4.json where Kanji/Hiragana fields were swapped or contained Kanji
SWAPPED_KANJI_FIXES: dict[str, tuple[str, str]] = {
    "次の課をよしゅうする": ("次の課を予習する", "よしゅうする"),
    "荷物をじゅんびする": ("荷物を準備する", "じゅんびする"),
    "彼にれんらくする": ("彼に連絡する", "れんらくする"),
    "一量を減らす": ("量を減らす", "へらす"),
}

HIRA_KANJI_FIXES: dict[str, str] = {
    "命令する": "めいれいする",
    "愛する": "あいする",
    "発見する": "はっけんする",
    "受験する": "じゅけんする",
    "人気がある": "にんきがある",
    "進学する": "しんがくする",
    "欠席する": "けっせきする",
    "合格する": "ごうかくする",
    "注意する": "ちゅういする",
    "故障する": "こしょうする",
    "電話にでる": "でんわにでる",
    "事故にあう": "じこにあう",
    "予習する": "よしゅうする",
    "準備する": "じゅんびする",
    "連絡する": "れんらくする",
    "参加する": "さんかする",
    "掃除する": "そうじする",
    "相談する": "そうだんする",
    "Vるきがない": "きがない",
    "に〜てんこうする": "てんこうする",
    "セットする": "せっとする",
    "メモをとる": "めもをとる",
    "始まる": "はじまる",
}

# Phrases where hiragana genuinely reads the entire noun + particle + predicate expression
FULL_PHRASE_EXPRESSIONS: set[str] = {
    "汗が出る",
    "声がする",
    "匂いがする",
    "留守番をする",
    "音がする",
    "味がする",
    "下を向く",
    "顔をする",
    "お腹が空く",
    "道に迷う",
    "具合が悪い",
    "具合がいい",
    "電話に出る",
    "事故にあう",
    "都合が悪い",
    "気持ちが悪い",
    "気持ちがいい",
    "メモを取る",
}

# Clean nouns extracted from context-prefix collocations (where raw hiragana only reads the predicate)
PREFIX_NOUN_EXTRAS: dict[str, list[tuple[str, str, str]]] = {
    "本": [("本", "ほん", "Sách")],
    "水": [("水", "みず", "Nước")],
    "弟": [("弟", "おとうと", "Em trai")],
    "子供": [("子供", "こども", "Trẻ em, con cái")],
    "子供時代": [("子供", "こども", "Trẻ em, con cái"), ("時代", "じだい", "Thời đại")],
    "夫": [("夫", "おっと", "Chồng")],
    "誘い": [("誘い", "さそい", "Lời mời, lời rủ")],
    "足": [("足", "あし", "Chân, bàn chân")],
    "肩": [("肩", "かた", "Vai")],
    "財布": [("財布", "さいふ", "Ví tiền")],
    "家族": [("家族", "かぞく", "Gia đình")],
    "言葉": [("言葉", "ことば", "Từ ngữ, ngôn ngữ")],
    "日本": [("日本", "にほん", "Nhật Bản")],
    "泥棒": [("泥棒", "どろぼう", "Kẻ trộm")],
    "友達": [("友達", "ともだち", "Bạn bè")],
    "友だち": [("友だち", "ともだち", "Bạn bè")],
    "絵": [("絵", "え", "Bức tranh")],
    "人々": [("人々", "ひとびと", "Mọi người")],
    "色々な国": [("色々", "いろいろ", "Nhiều, đa dạng"), ("国", "くに", "Đất nước")],
    "手": [("手", "て", "Tay")],
    "恋人": [("恋人", "こいびと", "Người yêu")],
    "大陸": [("大陸", "たいりく", "Đại lục, lục địa")],
    "背中": [("背中", "せなか", "Lưng")],
    "電話": [("電話", "でんわ", "Điện thoại")],
    "荷物": [("荷物", "にもつ", "Hành lý, bưu kiện")],
    "時計": [("時計", "とけい", "Đồng hồ")],
    "結婚": [("結婚", "けっこん", "Kết hôn")],
    "機械": [("機械", "きかい", "Máy móc")],
    "大学": [("大学", "だいがく", "Trường đại học")],
    "人口": [("人口", "じんこう", "Dân số")],
    "日本語": [("日本語", "にほんご", "Tiếng Nhật")],
    "皮": [("皮", "かわ", "Vỏ, da")],
    "技術": [("技術", "ぎじゅつ", "Kỹ thuật, công nghệ")],
    "事故": [("事故", "じこ", "Tai nạn, sự cố")],
    "家": [("家", "いえ", "Ngôi nhà")],
    "の家": [("家", "いえ", "Ngôi nhà")],
    "犬": [("犬", "いぬ", "Con chó")],
    "食べ物": [("食べ物", "たべもの", "Đồ ăn, thức ăn")],
    "先生": [("先生", "せんせい", "Giáo viên, thầy cô")],
    "彼": [("彼", "かれ", "Anh ấy, bạn trai")],
    "彼を食事": [("彼", "かれ", "Anh ấy, bạn trai"), ("食事", "しょくじ", "Bữa ăn, dùng bữa")],
    "学生": [("学生", "がくせい", "Học sinh, sinh viên")],
    "コンビニでお金": [("お金", "おかね", "Tiền bạc")],
    "お金": [("お金", "おかね", "Tiền bạc")],
    "彼女": [("彼女", "かのじょ", "Cô ấy, bạn gái")],
    "同じこ": [("同じ", "おなじ", "Giống nhau")],
    "同じこと": [("同じ", "おなじ", "Giống nhau")],
    "家具": [("家具", "かぐ", "Đồ nội thất")],
    "試験": [("試験", "しけん", "Kỳ thi, bài thi")],
    "操作": [("操作", "そうさ", "Thao tác, vận hành")],
    "北海道": [("北海道", "ほっかいどう", "Đảo Hokkaido")],
    "給料": [("給料", "きゅうりょう", "Tiền lương")],
    "勉強": [("勉強", "べんきょう", "Việc học tập")],
    "台風": [("台風", "たいふう", "Cơn bão")],
    "事実": [("事実", "じじつ", "Sự thật")],
    "気持ち": [("気持ち", "きもち", "Cảm giác, tâm trạng")],
    "大学院": [("大学院", "だいがくいん", "Cao học")],
    "会議": [("会議", "かいぎ", "Cuộc họp, hội nghị")],
    "会議の日": [("会議", "かいぎ", "Cuộc họp, hội nghị"), ("日", "ひ", "Ngày")],
    "経験": [("経験", "けいけん", "Kinh nghiệm")],
    "交通事故": [("交通", "こうつう", "Giao thông"), ("事故", "じこ", "Tai nạn")],
    "車": [("車", "くるま", "Xe hơi, ô tô")],
    "兄": [("兄", "あに", "Anh trai")],
    "約束": [("約束", "やくそく", "Lời hứa, cuộc hẹn")],
    "洗濯物": [("洗濯物", "せんたくもの", "Đồ giặt")],
    "生活": [("生活", "せいかつ", "Cuộc sống, sinh hoạt")],
    "空": [("空", "そら", "Bầu trời")],
    "数": [("数", "かず", "Con số, số lượng")],
    "次の課": [("次", "つぎ", "Tiếp theo"), ("課", "か", "Bài học, phòng ban")],
    "ものの中": [("中", "なか", "Bên trong")],
    "人": [("人", "ひと", "Người")],
    "学校": [("学校", "がっこう", "Trường học")],
    "辞書": [("辞書", "じしょ", "Từ điển")],
    "床": [("床", "ゆか", "Sàn nhà")],
    "花": [("花", "はな", "Bông hoa")],
    "道": [("道", "みち", "Con đường")],
    "宝くじ": [("宝くじ", "たからくじ", "Vé số")],
    "駅": [("駅", "えき", "Nhà ga")],
    "橋": [("橋", "はし", "Cây cầu")],
    "量": [("量", "りょう", "Lượng, số lượng")],
    "時間": [("時間", "じかん", "Thời gian")],
    "資料": [("資料", "しりょう", "Tài liệu, tư liệu")],
    "試合": [("試合", "しあい", "Trận đấu")],
    "氷": [("氷", "こおり", "Nước đá")],
    "角": [("角", "かど", "Góc, góc đường")],
    "写真": [("写真", "しゃしん", "Bức ảnh")],
    "自分": [("自分", "じぶん", "Bản thân")],
    "大阪": [("大阪", "おおさか", "Osaka")],
    "部屋": [("部屋", "へや", "Căn phòng")],
    "漢字": [("漢字", "かんじ", "Chữ Hán")],
    "作文": [("作文", "さくぶん", "Bài văn")],
    "仕事": [("仕事", "しごと", "Công việc")],
}

RENDAKU_MAP = {
    "か": "が", "き": "ぎ", "く": "ぐ", "け": "げ", "こ": "ご",
    "さ": "ざ", "し": "じ", "す": "ず", "せ": "ぜ", "そ": "ぞ",
    "た": "だ", "ち": "ぢ", "つ": "づ", "て": "で", "と": "ど",
    "は": "ば", "ひ": "び", "ふ": "ぶ", "へ": "べ", "ほ": "ぼ",
}
HANDAKU_MAP = {"は": "ぱ", "ひ": "ぴ", "ふ": "ぷ", "へ": "ぺ", "ほ": "ぽ"}
ALT_VOICED = {"ち": "じ", "つ": "ず"}

SPECIAL_READING_OVERRIDES: dict[tuple[str, str], tuple[str, str, bool]] = {
    ("家", "大家"): ("kun", "や", True),
    ("夜", "夜中"): ("kun", "よ", True),
    ("止", "タバコを止める"): ("kun", "や.める", True),
    ("強", "勉強"): ("on", "キョウ", False),
    ("勉", "勉強"): ("on", "ベン", False),
    ("計", "時計"): ("on", "ケイ", False),
}

# Remove false-positive prefix-verb assignments on prefix-only Kanji
MISLEADING_PAIR_BLOCKLIST: set[tuple[str, str]] = {
    ("時", "時間に間に合う"),
    ("自", "自分が間違う"),
    ("分", "自分が間違う"),
    ("彼", "彼を食事に誘う"),
    ("食", "彼を食事に誘う"),
    ("事", "彼を食事に誘う"),
}


def kata_to_hira(text: str) -> str:
    return "".join(chr(ord(c) - 0x60) if 0x30A1 <= ord(c) <= 0x30F6 else c for c in text)


def generate_phonetic_variants(reading_hira: str) -> set[str]:
    stem = reading_hira.replace(".", "").replace("-", "").strip()
    if not stem:
        return set()
    variants = {stem}
    first, rest = stem[0], stem[1:]
    if first in RENDAKU_MAP:
        variants.add(RENDAKU_MAP[first] + rest)
    if first in HANDAKU_MAP:
        variants.add(HANDAKU_MAP[first] + rest)
    if first in ALT_VOICED:
        variants.add(ALT_VOICED[first] + rest)

    for v in list(variants):
        if len(v) >= 2 and v[-1] in ("つ", "ち", "く", "き", "り"):
            variants.add(v[:-1] + "っ")
    return variants


def chapter_sort_key(ch_str: str) -> int:
    nums = re.findall(r"\d+", ch_str or "")
    return int(nums[0]) if nums else 999


def extract_vocab_mapping(vocab_list: list[dict]) -> tuple[list[str], dict[str, list[dict]]]:
    """Extract chronological Kanji list and per-Kanji vocabulary items from vocab_n4.json."""
    vocab_chronological = sorted(vocab_list, key=lambda e: chapter_sort_key(e.get("chapter", "")))
    kanji_to_vocabs: dict[str, list[dict]] = defaultdict(list)
    kanji_seen_words: dict[str, set[str]] = defaultdict(set)
    ordered_vocab_kanji: list[str] = []
    seen_kanji: set[str] = set()

    def add_vocab(ch: str, disp_k: str, core_k: str, hira: str, meaning: str, source: str) -> None:
        if (ch, disp_k) in MISLEADING_PAIR_BLOCKLIST:
            return
        if disp_k not in kanji_seen_words[ch]:
            kanji_seen_words[ch].add(disp_k)
            kanji_to_vocabs[ch].append({
                "kanji": disp_k,
                "core": core_k,
                "hiragana": hira,
                "tieng_viet": meaning,
                "source": source,
            })

    for entry in vocab_chronological:
        orig_k = entry["kanji"].strip()
        hira = entry["hiragana"].strip()
        meaning = entry["meaning"].strip()

        disp_k, hira = SWAPPED_KANJI_FIXES.get(orig_k, (orig_k, hira))
        hira = HIRA_KANJI_FIXES.get(hira, hira)

        for ch in KANJI_RE.findall(disp_k):
            if ch not in seen_kanji:
                seen_kanji.add(ch)
                ordered_vocab_kanji.append(ch)

        if not KANJI_RE.search(disp_k):
            continue

        # 1. Leading particle (e.g. を取り替える, に参る) -> keep full display string
        if re.match(r"^(を/と|に/と|を|に|が|と|へ|で|から)", disp_k):
            core = re.sub(r"^(を/と|に/と|を|に|が|と|へ|で|から)\s*", "", disp_k)
            for ch in KANJI_RE.findall(core):
                add_vocab(ch, disp_k, core, hira, meaning, "vocab_n4")
            continue

        # 2. Grammar notation cleanup
        if "danh động từ" in disp_k:
            add_vocab("中", "〜中", "中", "ちゅう", "Đang ~ (trong quá trình)", "vocab_n4")
            continue
        if disp_k == "Vる気がない":
            add_vocab("気", "気がない", "気がない", "きがない", "Không muốn làm, không có hứng", "vocab_n4")
            continue
        if orig_k == "同じことをくり返す":
            add_vocab("返", disp_k, "くり返す", hira, meaning, "vocab_n4")
            add_vocab("同", "同じ", "同じ", "おなじ", "Giống nhau", "prefix_noun")
            continue
        if orig_k == "時間に間に合う":
            add_vocab("間", disp_k, "間に合う", hira, meaning, "vocab_n4")
            add_vocab("合", disp_k, "間に合う", hira, meaning, "vocab_n4")
            add_vocab("時", "時間", "時間", "じかん", "Thời gian", "prefix_noun")
            add_vocab("間", "時間", "時間", "じかん", "Thời gian", "prefix_noun")
            continue

        # 3. Full-phrase expression where hiragana covers everything
        if disp_k in FULL_PHRASE_EXPRESSIONS:
            for ch in KANJI_RE.findall(disp_k):
                add_vocab(ch, disp_k, disp_k, hira, meaning, "vocab_n4")
            continue

        # 4. Context-prefix collocation: split on last particle before predicate
        m = re.match(r"^(.+)(に／と|を/と|で|から|を|に|が|と)([^をにがとでから]+)$", disp_k)
        if m:
            prefix, _, pred = m.group(1), m.group(2), m.group(3)
            for ch in KANJI_RE.findall(pred):
                add_vocab(ch, disp_k, pred, hira, meaning, "vocab_n4")
            pref_clean = prefix.replace("〜", "").strip()
            for nw, nh, nm in PREFIX_NOUN_EXTRAS.get(pref_clean, []):
                for ch in KANJI_RE.findall(nw):
                    add_vocab(ch, nw, nw, nh, nm, "prefix_noun")
            continue

        # 5. Plain word without particles
        for ch in KANJI_RE.findall(disp_k):
            add_vocab(ch, disp_k, disp_k, hira, meaning, "vocab_n4")

    return ordered_vocab_kanji, kanji_to_vocabs


def match_and_insert_vocab(item: dict, vobj: dict) -> tuple[bool, bool]:
    """Insert a vocabulary dict into the best matching am_on / am_kun reading of item.
    Returns (inserted, created_new_reading_group).
    """
    ch = item["kanji"]
    disp_k = vobj["kanji"]
    core_k = vobj["core"]
    hira_norm = kata_to_hira(vobj["hiragana"])
    meaning = vobj["tieng_viet"]

    existing_words = set()
    existing_cores = set()
    for r in item.get("am_on", []) + item.get("am_kun", []):
        for v in r.get("tu_vung", []):
            w = v["kanji"].strip()
            existing_words.add(w)
            existing_cores.add(re.sub(r"^(を/と|に/と|を|に|が|と|へ|で|から)\s*", "", w))

    if disp_k in existing_words:
        return False, False
    if vobj["source"] == "prefix_noun" and core_k in existing_cores:
        return False, False
    if disp_k == core_k and core_k in existing_words:
        return False, False

    # A. Explicit override
    if (ch, disp_k) in SPECIAL_READING_OVERRIDES:
        rtype, target_am, create_if_missing = SPECIAL_READING_OVERRIDES[(ch, disp_k)]
        rlist = item.setdefault("am_on" if rtype == "on" else "am_kun", [])
        found_r = next((r for r in rlist if r["am"] == target_am), None)
        created = False
        if found_r is None and create_if_missing:
            found_r = {"am": target_am, "tu_vung": []}
            rlist.append(found_r)
            created = True
        if found_r is not None:
            found_r["tu_vung"].append({"kanji": disp_k, "hiragana": vobj["hiragana"], "tieng_viet": meaning})
            return True, created

    # B. Phonetic alignment scoring across am_on and am_kun
    best: tuple[str, int] | None = None
    best_score = -1
    for rtype, rlist in [("on", item.get("am_on", [])), ("kun", item.get("am_kun", []))]:
        for idx, r in enumerate(rlist):
            parts = [p.strip() for p in re.split(r"[/,、]", r["am"]) if p.strip()]
            for p in parts:
                p_hira_full = kata_to_hira(p)
                stems = [(p_hira_full, True)]
                if "." in p:
                    stems.append((kata_to_hira(p.split(".")[0]), False))
                for st, is_full in stems:
                    for var in generate_phonetic_variants(st):
                        if var and var in hira_norm:
                            score = len(var) * 2 + (1 if is_full else 0)
                            ch_pos = core_k.find(ch)
                            if ch_pos != -1 and ch_pos + 1 < len(core_k):
                                nxt = core_k[ch_pos + 1]
                                if "\u3040" <= nxt <= "\u309f":
                                    rem = core_k[ch_pos + 1 :]
                                    if not rem.startswith("する") and rtype == "kun":
                                        score += 5
                            if score > best_score:
                                best_score = score
                                best = (rtype, idx)

    if best is not None:
        rtype, idx = best
        rlist = item["am_on"] if rtype == "on" else item["am_kun"]
        rlist[idx]["tu_vung"].append({
            "kanji": disp_k,
            "hiragana": vobj["hiragana"],
            "tieng_viet": meaning,
        })
        return True, False

    # Fallback: attach to first available reading group so no vocabulary is dropped
    fallback_list = item.get("am_on") or item.get("am_kun")
    if fallback_list:
        fallback_list[0]["tu_vung"].append({
            "kanji": disp_k,
            "hiragana": vobj["hiragana"],
            "tieng_viet": meaning,
        })
        return True, False
    return False, False


def sanitize_kanji_item(item: dict) -> None:
    """Remove blocklisted collocations and deduplicate tu_vung entries while preserving order."""
    ch = item["kanji"]
    for key in ("am_on", "am_kun"):
        cleaned_groups = []
        for r in item.get(key, []):
            seen_w: set[str] = set()
            deduped_v = []
            for v in r.get("tu_vung", []):
                w = v["kanji"].strip()
                if (ch, w) in MISLEADING_PAIR_BLOCKLIST:
                    continue
                if w not in seen_w:
                    seen_w.add(w)
                    raw_h = v["hiragana"].strip()
                    deduped_v.append({
                        "kanji": w,
                        "hiragana": HIRA_KANJI_FIXES.get(raw_h, raw_h),
                        "tieng_viet": v["tieng_viet"].strip(),
                    })
            if deduped_v:
                cleaned_groups.append({
                    "am": r["am"].strip(),
                    "tu_vung": deduped_v,
                })
        item[key] = cleaned_groups


def validate_dataset(dataset: list[dict], expected_kanji_set: set[str]) -> list[str]:
    """Run strict schema and quality checks over the merged Kanji dataset."""
    errors: list[str] = []
    seen_chars: set[str] = set()

    for idx, item in enumerate(dataset):
        ch = item.get("kanji", "").strip()
        if len(ch) != 1:
            errors.append(f"Item #{idx} invalid kanji: {ch!r}")
        if ch in seen_chars:
            errors.append(f"Duplicate kanji entry: {ch}")
        seen_chars.add(ch)

        if not item.get("han_viet", "").strip():
            errors.append(f"Kanji {ch} missing han_viet")

        cach_nho = item.get("cach_nho", "").strip()
        for prefix in ("Bộ thủ chính:", "Phân tích cấu tạo (Chiết tự):", "Mẹo nhớ tượng hình:"):
            if prefix not in cach_nho:
                errors.append(f"Kanji {ch} missing '{prefix}' in cach_nho")

        all_readings = item.get("am_on", []) + item.get("am_kun", [])
        if not all_readings:
            errors.append(f"Kanji {ch} has neither am_on nor am_kun")

        for r in all_readings:
            if not r.get("am", "").strip():
                errors.append(f"Kanji {ch} has reading with empty 'am'")
            if not r.get("tu_vung"):
                errors.append(f"Kanji {ch} reading {r.get('am')!r} has empty tu_vung")
            for v in r.get("tu_vung", []):
                if not v.get("kanji") or not v.get("hiragana") or not v.get("tieng_viet"):
                    errors.append(f"Kanji {ch} has incomplete vocab: {v}")
                if KANJI_RE.search(v.get("hiragana", "")):
                    errors.append(f"Kanji {ch} vocab {v.get('kanji')} has Kanji inside hiragana: {v.get('hiragana')}")

    missing_chars = expected_kanji_set - seen_chars
    if missing_chars:
        errors.append(f"Dataset is missing {len(missing_chars)} Kanji from vocab_n4.json: {''.join(sorted(missing_chars))}")

    return errors


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8")
    repo_root = Path(__file__).resolve().parents[2]

    parser = argparse.ArgumentParser(description="Analyze and sync vocab_n4.json into Seed/kanji_n4.json.")
    parser.add_argument("--vocab", type=Path, default=repo_root / "CrawData" / "nihongo" / "vocab_n4.json")
    parser.add_argument("--seed", type=Path, default=repo_root / "Source" / "Data" / "Seed" / "kanji_n4.json")
    parser.add_argument("--supplement", type=Path, default=repo_root / "CrawData" / "nihongo" / "kanji_n4_supplement.json")
    parser.add_argument("--dry-run", action="store_true", help="Analyze and validate without writing seed file.")
    args = parser.parse_args()

    vocab_list = json.loads(args.vocab.read_text(encoding="utf-8"))
    seed_list = json.loads(args.seed.read_text(encoding="utf-8"))
    supplement_map: dict[str, dict] = {}
    if args.supplement.exists():
        for entry in json.loads(args.supplement.read_text(encoding="utf-8")):
            supplement_map[entry["kanji"]] = entry

    ordered_vocab_kanji, kanji_to_vocabs = extract_vocab_mapping(vocab_list)
    existing_seed_chars = {x["kanji"] for x in seed_list}
    vocab_kanji_set = set(ordered_vocab_kanji)

    already_in_seed = vocab_kanji_set & existing_seed_chars
    missing_from_seed = [ch for ch in ordered_vocab_kanji if ch not in existing_seed_chars]

    print("=== KANJI N4 ANALYSIS REPORT ===")
    print(f"Total entries in {args.vocab.name}: {len(vocab_list)}")
    print(f"Total Kanji currently in {args.seed.name}: {len(seed_list)}")
    print(f"Distinct Kanji appearing in {args.vocab.name}: {len(vocab_kanji_set)}")
    print(f"  - Matched in seed: {len(already_in_seed)}")
    print(f"  - Missing from seed (to add): {len(missing_from_seed)}")

    merged_list = copy.deepcopy(seed_list)
    vocab_added_to_existing = 0
    new_reading_groups = 0

    # B. Enrich existing Kanji with missing vocabulary under On/Kun readings
    for item in merged_list:
        ch = item["kanji"]
        for vobj in kanji_to_vocabs.get(ch, []):
            inserted, created_group = match_and_insert_vocab(item, vobj)
            if inserted:
                vocab_added_to_existing += 1
            if created_group:
                new_reading_groups += 1
        sanitize_kanji_item(item)

    # C. Append newly discovered Kanji with curated mnemonics, readings, and vocabulary
    kanji_added = 0
    for ch in missing_from_seed:
        if ch not in supplement_map:
            print(f"[ERROR] Missing curated supplement data for new Kanji: {ch}", file=sys.stderr)
            return 1
        new_item = copy.deepcopy(supplement_map[ch])
        for vobj in kanji_to_vocabs.get(ch, []):
            match_and_insert_vocab(new_item, vobj)
        sanitize_kanji_item(new_item)
        merged_list.append(new_item)
        kanji_added += 1

    # D. Validate final dataset
    errors = validate_dataset(merged_list, existing_seed_chars | vocab_kanji_set)
    total_vocab = sum(
        len(v)
        for item in merged_list
        for r in item.get("am_on", []) + item.get("am_kun", [])
        for v in [r.get("tu_vung", [])]
    )

    print("\n=== MERGE & VALIDATION SUMMARY ===")
    print(f"Vocabulary added to existing Kanji: {vocab_added_to_existing} (+{new_reading_groups} new reading groups)")
    print(f"New Kanji added: {kanji_added}")
    print(f"Final Kanji count: {len(merged_list)}")
    print(f"Final total vocabulary count across readings: {total_vocab}")

    if errors:
        print(f"\n[FAILED] Found {len(errors)} validation errors:", file=sys.stderr)
        for err in errors[:25]:
            print(f"  - {err}", file=sys.stderr)
        return 1

    print("Validation status: PASSED (0 errors)")

    if not args.dry_run:
        args.seed.write_text(json.dumps(merged_list, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        print(f"Successfully updated {args.seed}")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
