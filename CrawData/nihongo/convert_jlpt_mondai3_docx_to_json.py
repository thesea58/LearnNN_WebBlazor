#!/usr/bin/env python3
"""
Converts CrawData/nihongo/tong-on-200-cau-tu-vung-mondai3-jlpt-n4.docx into a structured,
validated UTF-8 JSON dataset for LearnNN's JLPT N4 Mondai 3 practice module.

Key JLPT N4 Mondai 3 rules enforced:
  - All 4 multiple-choice options are converted from Kanji to authentic Hiragana/Katakana
    (zero Kanji displayed while answering, matching real JLPT N4 Mondai 3 exam format).
  - Original Kanji option forms are preserved in `options_kanji` so they are revealed
    strictly during explanation and post-answer review.
  - Every sentence includes contextually verified `{Kanji|hiragana}` furigana on all Kanji
    while keeping the blank target `＿＿＿` plain.
  - Part 4 (Q171-Q200, supplementary set where source DOCX placed all answers at option 1)
    has its 4 choices deterministically balanced across positions 1..4 so sequential practice
    remains genuine.

Outputs:
  1. CrawData/nihongo/jlpt_n4_mondai3_200.json
  2. Source/Data/Seed/jlpt_n4_mondai3_200.json
"""

from __future__ import annotations

import json
import random
import re
import sys
import zipfile
import xml.etree.ElementTree as ET
from pathlib import Path

sys.stdout.reconfigure(encoding="utf-8")

W_NS = "http://schemas.openxmlformats.org/wordprocessingml/2006/main"
NS = {"w": W_NS}

RUBY_TOKEN_RE = re.compile(r"\{([^{}|]+)\|([^{}|]+)\}")
KANJI_CHAR_RE = re.compile(r"[\u4e00-\u9fff々]")
HIRAGANA_READING_RE = re.compile(r"^[\u3040-\u309fー]+$")
PURE_KANA_OPTION_RE = re.compile(r"^[\u3040-\u309f\u30a0-\u30ffー]+$")

# Complete, context-verified mapping from every unique Kanji-containing option in the DOCX
# to pure Hiragana / Katakana (preserving Katakana loanwords such as レンジ in 電子レンジ).
OPTION_KANJI_TO_KANA: dict[str, str] = {
    "お世話": "おせわ",
    "お土産": "おみやげ",
    "お客様": "おきゃくさま",
    "お礼": "おれい",
    "お見舞い": "おみまい",
    "お辞儀": "おじぎ",
    "お酒": "おさけ",
    "お金": "おかね",
    "お釣り": "おつり",
    "お願い": "おねがい",
    "お風呂": "おふろ",
    "ご飯": "ごはん",
    "丁寧": "ていねい",
    "丁寧な": "ていねいな",
    "丈夫": "じょうぶ",
    "丈夫で": "じょうぶで",
    "丈夫に": "じょうぶに",
    "上がって": "あがって",
    "下がって": "さがって",
    "下げて": "さげて",
    "下手な": "へたな",
    "不便": "ふべん",
    "不便な": "ふべんな",
    "世話": "せわ",
    "中": "なか",
    "中止": "ちゅうし",
    "丸い": "まるい",
    "乗って": "のって",
    "乗り換えました": "のりかえました",
    "乾いて": "かわいて",
    "予定": "よてい",
    "予約": "よやく",
    "予習": "よしゅう",
    "二つで": "ふたつで",
    "二人で": "ふたりで",
    "二日で": "ふつかで",
    "件": "けん",
    "休んで": "やすんで",
    "会わない": "あわない",
    "伝えて": "つたえて",
    "伝えない": "つたえない",
    "伝えないで": "つたえないで",
    "伝えました": "つたえました",
    "低い": "ひくい",
    "体": "からだ",
    "便利": "べんり",
    "倒れて": "たおれて",
    "借りました": "かりました",
    "働いて": "はたらいて",
    "元気": "げんき",
    "元気で": "げんきで",
    "先に": "さきに",
    "先輩": "せんぱい",
    "先週": "せんしゅう",
    "入りましょう": "はいりましょう",
    "入れます": "いれます",
    "公園": "こうえん",
    "具合": "ぐあい",
    "写って": "うつって",
    "写真": "しゃしん",
    "出かけました": "でかけました",
    "出席": "しゅっせき",
    "出席して": "しゅっせきして",
    "出発": "しゅっぱつ",
    "分からない": "わからない",
    "切って": "きって",
    "切れました": "きれました",
    "切手": "きって",
    "切符": "きっぷ",
    "利用": "りよう",
    "割って": "わって",
    "割れて": "われて",
    "勉強して": "べんきょうして",
    "動きました": "うごきました",
    "包んで": "つつんで",
    "十分": "じゅうぶん",
    "卒業": "そつぎょう",
    "卒業して": "そつぎょうして",
    "危険": "きけん",
    "危険な": "きけんな",
    "厚い": "あつい",
    "厳しい": "きびしい",
    "反対": "はんたい",
    "取らないで": "とらないで",
    "取りました": "とりました",
    "受付": "うけつけ",
    "名前": "なまえ",
    "吹いて": "ふいて",
    "咲く": "さく",
    "喜びました": "よろこびました",
    "嘘": "うそ",
    "回って": "まわって",
    "困りました": "こまりました",
    "増えて": "ふえて",
    "壊して": "こわして",
    "声": "こえ",
    "変な": "へんな",
    "多い": "おおい",
    "夢": "ゆめ",
    "大事": "だいじ",
    "大事に": "だいじに",
    "大切に": "たいせつに",
    "天気": "てんき",
    "太い": "ふとい",
    "太って": "ふとって",
    "失敗": "しっぱい",
    "失礼": "しつれい",
    "始めないで": "はじめないで",
    "嫌い": "きらい",
    "安全": "あんぜん",
    "安心": "あんしん",
    "家賃": "やちん",
    "寂しい": "さびしい",
    "寄って": "よって",
    "寄りました": "よりました",
    "寒く": "さむく",
    "寒くて": "さむくて",
    "封筒": "ふうとう",
    "小さい": "ちいさい",
    "届いて": "とどいて",
    "届きました": "とどきました",
    "届けて": "とどけて",
    "工事": "こうじ",
    "帽子": "ぼうし",
    "広い": "ひろい",
    "店員": "てんいん",
    "引いて": "ひいて",
    "引き出して": "ひきだして",
    "引っ越しました": "ひっこしました",
    "弱い": "よわい",
    "弱くて": "よわくて",
    "強くて": "つよくて",
    "往復": "おうふく",
    "復習": "ふくしゅう",
    "心": "こころ",
    "心配": "しんぱい",
    "必ず": "かならず",
    "必要": "ひつよう",
    "忘れて": "わすれて",
    "忘れない": "わすれない",
    "忘れました": "わすれました",
    "忙しい": "いそがしい",
    "思い出": "おもいで",
    "思わない": "おもわない",
    "急いで": "いそいで",
    "急ぎ": "いそぎ",
    "急に": "きゅうに",
    "悲しい": "かなしい",
    "意見": "いけん",
    "慣れました": "なれました",
    "戻って": "もどって",
    "手": "て",
    "手伝って": "てつだって",
    "払いましょう": "はらいましょう",
    "払って": "はらって",
    "投げました": "なげました",
    "折って": "おって",
    "折れて": "おれて",
    "招待": "しょうたい",
    "拾いました": "ひろいました",
    "拾って": "ひろって",
    "持ちます": "もちます",
    "持って": "もって",
    "挨拶して": "あいさつして",
    "振り込み": "ふりこみ",
    "振り込んで": "ふりこんで",
    "捕まえて": "つかまえて",
    "捕まりません": "つかまりません",
    "捨てて": "すてて",
    "捨てないで": "すてないで",
    "捨てました": "すてました",
    "掛けて": "かけて",
    "探して": "さがして",
    "探しました": "さがしました",
    "探します": "さがします",
    "描いて": "かいて",
    "揺れて": "ゆれて",
    "支度": "したく",
    "故障": "こしょう",
    "教育": "きょういく",
    "数えて": "かぞえて",
    "早い": "はやい",
    "早く": "はやく",
    "明るい": "あかるい",
    "時計": "とけい",
    "普通で": "ふつうで",
    "景色": "けしき",
    "暇": "ひま",
    "暑く": "あつく",
    "暖かく": "あたたかく",
    "暖房": "だんぼう",
    "暗い": "くらい",
    "曲がって": "まがって",
    "曲がる": "まがる",
    "書きました": "かきました",
    "最近": "さいきん",
    "服": "ふく",
    "本当に": "ほんとうに",
    "来週": "らいしゅう",
    "案内": "あんない",
    "案内して": "あんないして",
    "案内しました": "あんないしました",
    "植えないで": "うえないで",
    "楽しい": "たのしい",
    "橋": "はし",
    "止まって": "とまって",
    "止まる": "とまる",
    "止めて": "とめて",
    "止めないで": "とめないで",
    "歯": "は",
    "残って": "のこって",
    "残念": "ざんねん",
    "残念に": "ざんねんに",
    "比べて": "くらべて",
    "気": "き",
    "気分": "きぶん",
    "気持ち": "きもち",
    "汚い": "きたない",
    "決して": "けっして",
    "決めないで": "きめないで",
    "決めました": "きめました",
    "決めましょう": "きめましょう",
    "沸かして": "わかして",
    "沸かします": "わかします",
    "治って": "なおって",
    "治りました": "なおりました",
    "注意": "ちゅうい",
    "派手": "はで",
    "浅い": "あさい",
    "海": "うみ",
    "消えて": "きえて",
    "涼しく": "すずしく",
    "深い": "ふかい",
    "混んで": "こんで",
    "渡りました": "わたりました",
    "渡る": "わたる",
    "測って": "はかって",
    "準備": "じゅんび",
    "濡れて": "ぬれて",
    "火": "ひ",
    "火事": "かじ",
    "無理": "むり",
    "無理に": "むりに",
    "焼けて": "やけて",
    "熱がした": "ねつがした",
    "熱く": "あつく",
    "熱心に": "ねっしんに",
    "片付けて": "かたづけて",
    "犬": "いぬ",
    "狭い": "せまい",
    "狭くて": "せまくて",
    "理由": "りゆう",
    "甘い": "あまい",
    "生える": "はえる",
    "用意": "ようい",
    "留守": "るす",
    "番": "ばん",
    "病気が出た": "びょうきがでた",
    "痛い": "いたい",
    "直して": "なおして",
    "相談": "そうだん",
    "相談して": "そうだんして",
    "眠い": "ねむい",
    "眼鏡": "めがね",
    "着く": "つく",
    "知らない": "しらない",
    "知りません": "しりません",
    "短い": "みじかい",
    "研究": "けんきゅう",
    "破って": "やぶって",
    "硬い": "かたい",
    "社員": "しゃいん",
    "空": "そら",
    "空気": "くうき",
    "立てました": "たてました",
    "答えないで": "こたえないで",
    "簡単": "かんたん",
    "簡単に": "かんたんに",
    "約束": "やくそく",
    "細い": "ほそい",
    "紹介": "しょうかい",
    "紹介しました": "しょうかいしました",
    "終わって": "おわって",
    "経験": "けいけん",
    "結果": "けっか",
    "結構": "けっこう",
    "絵": "え",
    "続けました": "つづけました",
    "置いて": "おいて",
    "美しい": "うつくしい",
    "習慣": "しゅうかん",
    "聞きます": "ききます",
    "聞こえます": "きこえます",
    "自由": "じゆう",
    "自転車": "じてんしゃ",
    "興味": "きょうみ",
    "若い": "わかい",
    "苦い": "にがい",
    "苦しい": "くるしい",
    "草": "くさ",
    "落ちて": "おちて",
    "落ちました": "おちました",
    "落として": "おとして",
    "落としました": "おとしました",
    "葉書": "はがき",
    "薄い": "うすい",
    "薄く": "うすく",
    "行く": "いく",
    "行けませんでした": "いけませんでした",
    "複雑": "ふくざつ",
    "複雑に": "ふくざつに",
    "褒められました": "ほめられました",
    "見えます": "みえます",
    "見つかりません": "みつかりません",
    "見ました": "みました",
    "見学": "けんがく",
    "見物": "けんぶつ",
    "規則": "きそく",
    "覚えない": "おぼえない",
    "覚えないで": "おぼえないで",
    "覚えました": "おぼえました",
    "親切": "しんせつ",
    "親切な": "しんせつな",
    "親切に": "しんせつに",
    "触りません": "さわりません",
    "計画": "けいかく",
    "誘い": "さそい",
    "誘いました": "さそいました",
    "誘いましょう": "さそいましょう",
    "誘われました": "さそわれました",
    "説明": "せつめい",
    "読みます": "よみます",
    "読んで": "よんで",
    "調べて": "しらべて",
    "謝りました": "あやまりました",
    "謝りませんでした": "あやまりませんでした",
    "貯金": "ちょきん",
    "買いました": "かいました",
    "貸しました": "かしました",
    "賛成": "さんせい",
    "賛成して": "さんせいして",
    "質問": "しつもん",
    "走って": "はしって",
    "趣味": "しゅみ",
    "足": "あし",
    "足りて": "たりて",
    "軽い": "かるい",
    "辛い": "からい",
    "迎え": "むかえ",
    "迎えて": "むかえて",
    "迎えました": "むかえました",
    "近く": "ちかく",
    "返事": "へんじ",
    "返事して": "へんじして",
    "迷惑": "めいわく",
    "送って": "おくって",
    "送りました": "おくりました",
    "通って": "とおって",
    "通りました": "とおりました",
    "通る": "とおる",
    "速い": "はやい",
    "連絡": "れんらく",
    "進みました": "すすみました",
    "遅く": "おそく",
    "遅れる": "おくれる",
    "遅刻して": "ちこくして",
    "運んで": "はこんで",
    "運動": "うんどう",
    "運転": "うんてん",
    "過ぎました": "すぎました",
    "遠く": "とおく",
    "遠慮": "えんりょ",
    "適当に": "てきとうに",
    "邪魔": "じゃま",
    "都合": "つごう",
    "重く": "おもく",
    "閉じました": "とじました",
    "閉まりました": "しまりました",
    "閉めて": "しめて",
    "閉めないで": "しめないで",
    "閉めました": "しめました",
    "開きます": "ひらきます",
    "開けました": "あけました",
    "開店": "かいてん",
    "間に合いませんでした": "まにあいませんでした",
    "間に合う": "まにあう",
    "関係": "かんけい",
    "降りて": "おりて",
    "降りました": "おりました",
    "集まって": "あつまって",
    "集まりました": "あつまりました",
    "集めないで": "あつめないで",
    "難しい": "むずかしい",
    "雨": "あめ",
    "雪": "ゆき",
    "電子レンジ": "でんしレンジ",
    "電気": "でんき",
    "電話": "でんわ",
    "静か": "しずか",
    "面白い": "おもしろい",
    "預けて": "あずけて",
    "頼まないで": "たのまないで",
    "頼まれました": "たのまれました",
    "頼んで": "たのんで",
    "顔": "かお",
    "風": "かぜ",
    "飲みたい": "のみたい",
    "飲めない": "のめない",
    "飾りました": "かざりました",
    "首": "くび",
    "駅": "えき",
    "髪": "かみ",
    "魚": "さかな",
    "黒い": "くろい",
}

# Contextually verified Furigana ({Kanji|hiragana}) for EVERY Kanji in all 200 Mondai 3 sentences.
# The fill-in-the-blank target `＿＿＿` is always kept plain outside braces.
SENTENCE_FURIGANA_MAP: dict[int, str] = {
    1: "{佐藤|さとう}さんがけがをしたと{聞|き}いて、みんな＿＿＿しました。",
    2: "{私|わたし}は{将来|しょうらい}{歌手|かしゅ}になりたいという＿＿＿があります。",
    3: "リーさん、{今度|こんど}のパーティーに＿＿＿{来|き}てくださいね。",
    4: "これからこの{機械|きかい}の{使|つか}い{方|かた}を＿＿＿しますから、よく{聞|き}いてください。",
    5: "{歯|は}が{弱|よわ}いので、＿＿＿ものが{食|た}べられません。",
    6: "{森|もり}さんをデートに＿＿＿が、{行|い}けないと{言|い}われました。",
    7: "{息子|むすこ}の{背|せ}が１{年|ねん}で５＿＿＿{高|たか}くなりました。",
    8: "{店|みせ}で３{台|だい}のパソコンを＿＿＿、{一番|いちばん}{軽|かる}いものを{選|えら}びました。",
    9: "あの{家|いえ}の{電気|でんき}がついていませんね。どうやら＿＿＿のようです。",
    10: "{家|いえ}の{鍵|かぎ}を{探|さが}していますが、まだ＿＿＿。",
    11: "{電車|でんしゃ}からバスに＿＿＿。",
    12: "あのレストランの＿＿＿には、{英語|えいご}の{説明|せつめい}も{書|か}いてあります。",
    13: "{先月|せんげつ}{大学|だいがく}を＿＿＿して、{今|いま}は{日本|にほん}で{働|はたら}いています。",
    14: "この{道|みち}は{今|いま}＿＿＿{中|ちゅう}なので、{通|とお}ることができません。",
    15: "お{皿|さら}を{落|お}として、１{枚|まい}＿＿＿しまいました。",
    16: "{日本語|にほんご}が{正|ただ}しいかどうか{分|わ}かりません。もう{一度|いちど}＿＿＿してください。",
    17: "どこへ{旅行|りょこう}に{行|い}くか、クラスのみんなの＿＿＿を{聞|き}いて{決|き}めました。",
    18: "{両親|りょうしん}がベトナムから{遊|あそ}びに{来|く}るので、{空港|くうこう}へ＿＿＿に{行|い}きます。",
    19: "この{肉|にく}は{硬|かた}いので、よく＿＿＿{食|た}べてください。",
    20: "{今日|きょう}はパーティーがあるので、{部屋|へや}に{花|はな}を＿＿＿。",
    21: "もう{新|あたら}しい{仕事|しごと}に＿＿＿か。",
    22: "{雨|あめ}が＿＿＿、いい{天気|てんき}になりました。",
    23: "この{子|こ}は＿＿＿ので、あまり{人|ひと}と{話|はな}しません。",
    24: "{私|わたし}が{入院|にゅういん}したとき、{友達|ともだち}が＿＿＿に{来|き}てくれました。",
    25: "{来月|らいげつ}{国|くに}へ{帰|かえ}るので、{飛行機|ひこうき}の{切符|きっぷ}を＿＿＿しました。",
    26: "{来週|らいしゅう}テストがあるので、{今週|こんしゅう}は＿＿＿{勉強|べんきょう}しています。",
    27: "テーブルからコップを＿＿＿、{割|わ}ってしまいました。",
    28: "この{国|くに}には、{誕生日|たんじょうび}に{特別|とくべつ}な{料理|りょうり}を{食|た}べる＿＿＿があります。",
    29: "ドアの{横|よこ}の＿＿＿を{押|お}すと、{部屋|へや}の{電気|でんき}がつきます。",
    30: "{今晩|こんばん}どこで{食|た}べるか、{早|はや}く＿＿＿。",
    31: "とても{行|い}きたかったのに、{旅行|りょこう}が{中止|ちゅうし}になって＿＿＿です。",
    32: "なくした{鍵|かぎ}を＿＿＿が、どこにもありません。",
    33: "スポーツのあとでシャワーを{浴|あ}びるのは、＿＿＿がいいです。",
    34: "{日本|にほん}へ{旅行|りょこう}に{行|い}ったとき、たくさんのいい＿＿＿をしました。",
    35: "{雨|あめ}が{降|ふ}ってきたので、{散歩|さんぽ}するのを＿＿＿。",
    36: "{荷物|にもつ}が{多|おお}いので、{山田|やまだ}さんが{引|ひ}っ{越|こ}しを＿＿＿くれました。",
    37: "{先週|せんしゅう}どうして{学校|がっこう}に{来|こ}なかったのか、{森|もり}さんに＿＿＿を{聞|き}きました。",
    38: "＿＿＿しないで、たくさん{食|た}べてください。",
    39: "お{客様|きゃくさま}に{部長|ぶちょう}の{部屋|へや}を＿＿＿しました。",
    40: "テストの{前|まえ}に、{習|なら}ったところを＿＿＿しなければなりません。",
    41: "このコーヒーは{色|いろ}が{黒|くろ}くて、とても＿＿＿です。",
    42: "もっと＿＿＿{勉強|べんきょう}しなさい。",
    43: "{今晩|こんばん}は{特|とく}に＿＿＿がありませんから、{暇|ひま}です。",
    44: "ここにゴミを＿＿＿ください。",
    45: "かぜがまだ＿＿＿いません。",
    46: "この＿＿＿は{熱|あつ}くておいしいです。",
    47: "{私|わたし}は{車|くるま}に{乗|の}ると、いつも＿＿＿が{悪|わる}くなります。",
    48: "{火事|かじ}で{家|いえ}が＿＿＿しまいました。",
    49: "{私|わたし}の{日本語|にほんご}はまだ{下手|へた}ですから、そんなに＿＿＿ください。",
    50: "{熱|ねつ}があるので、{病院|びょういん}に＿＿＿から{会社|かいしゃ}へ{行|い}きます。",
    51: "{今朝|けさ}{洗|あら}った{服|ふく}が、まだ＿＿＿いません。",
    52: "{彼|かれ}はいつも＿＿＿{勉強|べんきょう}しています。",
    53: "{私|わたし}は{日本|にほん}の{漫画|まんが}に＿＿＿があります。",
    54: "テニスの＿＿＿がよく{分|わ}かりません。",
    55: "{旅行|りょこう}の{荷物|にもつ}は、もう＿＿＿できましたか。",
    56: "{弟|おとうと}と＿＿＿、{母|はは}にプレゼントを{選|えら}びました。",
    57: "{荷物|にもつ}をあそこへ＿＿＿ください。",
    58: "この{機械|きかい}は、{使|つか}い{方|かた}を{間違|まちが}えるととても＿＿＿です。",
    59: "{玄関|げんかん}の{前|まえ}に{車|くるま}を＿＿＿ください。",
    60: "{大学|だいがく}の＿＿＿が、この{会社|かいしゃ}で{働|はたら}いています。",
    61: "{出|で}かける{前|まえ}に、{電気|でんき}が{消|き}えているかどうか＿＿＿しました。",
    62: "{両親|りょうしん}が{遊|あそ}びに{来|き}たので、{東京|とうきょう}を＿＿＿しました。",
    63: "{約束|やくそく}の{時間|じかん}に{遅|おく}れたのに、みんなに＿＿＿。",
    64: "この{猫|ねこ}は＿＿＿いるので、{重|おも}いです。",
    65: "みんなで{考|かんが}えれば、いい＿＿＿が{出|で}るかもしれません。",
    66: "{日本|にほん}で{買|か}った{本|ほん}を{国|くに}へ＿＿＿。",
    67: "いいにおいが＿＿＿ね。{何|なに}を{作|つく}っているんですか。",
    68: "{母|はは}の{病気|びょうき}がすっかり＿＿＿。",
    69: "{傘|かさ}を＿＿＿{歩|ある}いている{人|ひと}がいるから、{雨|あめ}が{降|ふ}っているのでしょう。",
    70: "たくさん{話|はな}したので、＿＿＿が{痛|いた}くなりました。",
    71: "{乗|の}った{電車|でんしゃ}がとても＿＿＿いて、{座|すわ}れませんでした。",
    72: "{日本|にほん}に{来|き}てから、いろいろな＿＿＿をしました。",
    73: "{小学生|しょうがくせい}に{好|す}きな{漫画|まんが}の＿＿＿をしました。",
    74: "アパートの＿＿＿は１か{月|げつ}に７{万円|まんえん}です。",
    75: "この{写真|しゃしん}に＿＿＿いるのは、{私|わたし}の{両親|りょうしん}です。",
    76: "{新幹線|しんかんせん}の{切符|きっぷ}は{片道|かたみち}１{万円|まんえん}ですが、＿＿＿なら２{万円|まんえん}です。",
    77: "{引|ひ}っ{越|こ}しのとき、お{皿|さら}を{紙|かみ}で＿＿＿、{箱|はこ}に{入|い}れました。",
    78: "{昨日|きのう}{作|つく}ったカレーを＿＿＿で{温|あたた}めて{食|た}べました。",
    79: "どこへ{行|い}くか、クラスのみんなの＿＿＿を{聞|き}いて{決|き}めました。",
    80: "{先週|せんしゅう}{買|か}ったベッドが、{今日|きょう}{家|いえ}に＿＿＿。",
    81: "１２{時|じ}を＿＿＿から、{昼休|ひるやす}みにしましょう。",
    82: "{今日|きょう}は{人|ひと}が{少|すく}ないので、１０{個|こ}で＿＿＿です。",
    83: "{子|こ}どものころ、{弟|おとうと}とけんかして{父|ちち}によく＿＿＿。",
    84: "{買|か}い{物|もの}をたくさんしたので、{財布|さいふ}に５００{円|えん}しか＿＿＿いません。",
    85: "{弟|おとうと}が{階段|かいだん}から＿＿＿、けがをしました。",
    86: "{会社|かいしゃ}で{新|あたら}しい＿＿＿が{決|き}まりました。",
    87: "{来週|らいしゅう}から{本屋|ほんや}で＿＿＿をします。",
    88: "{明日|あした}{友達|ともだち}とプールへ{行|い}く＿＿＿をしました。",
    89: "{拾|ひろ}った{落|お}とし{物|もの}は、{受付|うけつけ}に＿＿＿ください。",
    90: "{毎日|まいにち}{一人|ひとり}でご{飯|はん}を{食|た}べるのは＿＿＿です。",
    91: "いつも＿＿＿してくれて、ありがとうございます。",
    92: "＿＿＿がなくなって、バイクが{動|うご}かなくなりました。",
    93: "{病気|びょうき}で{休|やす}むことを、{部長|ぶちょう}に＿＿＿しました。",
    94: "{分|わ}からない{言葉|ことば}は、{辞書|じしょ}で＿＿＿ください。",
    95: "まだ{来|き}ていない{人|ひと}がいるので、パーティーを＿＿＿ください。",
    96: "どうぞ、そのいすに＿＿＿ください。",
    97: "この{機械|きかい}は＿＿＿{使|つか}うことができます。",
    98: "{妹|いもうと}の{誕生日|たんじょうび}に＿＿＿を{買|か}いました。",
    99: "ここに{花|はな}を＿＿＿ください。",
    100: "えさをやったり{散歩|さんぽ}させたり、{毎日|まいにち}{犬|いぬ}の＿＿＿をしています。",
    101: "{私|わたし}と{妹|いもうと}は＿＿＿{住|す}んでいます。",
    102: "＿＿＿ので、{学校|がっこう}を{休|やす}んで{家|いえ}で{寝|ね}ていました。",
    103: "{田中|たなか}さんに＿＿＿をかけてください。",
    104: "きれいな＿＿＿の{中|なか}に、{手紙|てがみ}が{入|はい}っていました。",
    105: "{体|からだ}の＿＿＿が{悪|わる}いです。",
    106: "{暗|くら}いですね。{部屋|へや}の＿＿＿をつけてください。",
    107: "＿＿＿に{入|はい}ったので、{体|からだ}が{温|あたた}まりました。",
    108: "{絵|え}はがきを{送|おく}りたいのですが、いくら＿＿＿を{払|はら}えばいいですか。",
    109: "あの＿＿＿を{渡|わた}ると、すぐ{美術館|びじゅつかん}が{見|み}えます。",
    110: "{受付|うけつけ}で＿＿＿を{払|はら}ってください。",
    111: "お{湯|ゆ}を＿＿＿ください。",
    112: "{私|わたし}は＿＿＿は、するより{見|み}るほうが{好|す}きです。",
    113: "{山川|やまかわ}さんと＿＿＿で{食事|しょくじ}をしました。",
    114: "{窓|まど}の＿＿＿をきれいに{磨|みが}きました。",
    115: "ご{飯|はん}のあとで、＿＿＿を２{杯|はい}{飲|の}みました。",
    116: "{試験|しけん}が{近|ちか}いので、たくさん＿＿＿をしました。",
    117: "＿＿＿で{洋服|ようふく}を{買|か}いました。",
    118: "{駅前|えきまえ}の＿＿＿は、{食料品|しょくりょうひん}がとても{安|やす}いです。",
    119: "＿＿＿をして、{外国|がいこく}へ{旅行|りょこう}に{行|い}きます。",
    120: "{教会|きょうかい}で＿＿＿が{開|ひら}かれました。",
    121: "{寒|さむ}いので、＿＿＿をかぶって{出|で}かけました。",
    122: "{朝|あさ}と{夜|よる}、＿＿＿を{磨|みが}きます。",
    123: "{言葉|ことば}の{意味|いみ}が{分|わ}からないときは、{辞書|じしょ}で＿＿＿。",
    124: "{雨|あめ}が{降|ふ}ってきたので、{傘|かさ}を＿＿＿います。",
    125: "{分|わ}かった{人|ひと}は、＿＿＿を{挙|あ}げてください。",
    126: "{駅|えき}で＿＿＿{人|ひと}に{道|みち}を{聞|き}かれました。",
    127: "タクシーで{行|い}けば、パーティーの{時間|じかん}に＿＿＿でしょう。",
    128: "{図書館|としょかん}で{本|ほん}を＿＿＿。",
    129: "{暑|あつ}いので、{窓|まど}を＿＿＿。",
    130: "{色々|いろいろ}＿＿＿になって、ありがとうございました。",
    131: "{暖房|だんぼう}をつけたので、{部屋|へや}が＿＿＿なりました。",
    132: "この{薬|くすり}はとても＿＿＿です。",
    133: "{先生|せんせい}から＿＿＿{本|ほん}をいただきました。",
    134: "{体|からだ}が＿＿＿ので、よくかぜをひきます。",
    135: "{財布|さいふ}を{落|お}として{困|こま}っていたら、＿＿＿{人|ひと}がお{金|かね}を{貸|か}してくれました。",
    136: "{高|たか}い{山|やま}に{登|のぼ}ると、{空気|くうき}が＿＿＿なります。",
    137: "{糸|いと}のように＿＿＿{髪|かみ}の{毛|け}ですね。",
    138: "ちょっと＿＿＿から、{電気|でんき}をつけましょう。",
    139: "{明日|あした}までに＿＿＿この{仕事|しごと}を{終|お}わらせなければなりません。",
    140: "{忙|いそが}しかったので、＿＿＿{昼|ひる}ご{飯|はん}を{食|た}べていません。",
    141: "いらっしゃいませ。どうぞ＿＿＿へお{入|はい}りください。",
    142: "{一生懸命|いっしょうけんめい}{勉強|べんきょう}したから、{明日|あした}の{試験|しけん}は＿＿＿{大丈夫|だいじょうぶ}でしょう。",
    143: "{遅|おく}れてすみません。バスが＿＿＿{来|こ}なかったんです。",
    144: "{午後|ごご}から{雨|あめ}が{降|ふ}ると{聞|き}きましたが、＿＿＿{降|ふ}り{始|はじ}めましたね。",
    145: "お{世話|せわ}になった{田中|たなか}さんのことは、＿＿＿{忘|わす}れません。",
    146: "{土曜日|どようび}の{飛行機|ひこうき}の{切符|きっぷ}は、＿＿＿{売|う}り{切|き}れました。",
    147: "{昨日|きのう}のテストは、＿＿＿{難|むずか}しくなかったです。",
    148: "＿＿＿{練習|れんしゅう}しても、{上手|じょうず}になりません。",
    149: "バスが{来|く}るまで、＿＿＿{時間|じかん}があります。",
    150: "{宿題|しゅくだい}が＿＿＿{終|お}わりました。２{時間|じかん}もかかりました。",
    151: "まだ{仕事|しごと}があるので、＿＿＿{帰|かえ}ってください。",
    152: "{壁|かべ}にきれいな＿＿＿を{描|か}きました。",
    153: "{毎日|まいにち}＿＿＿を{散歩|さんぽ}させます。",
    154: "{強|つよ}い＿＿＿が{吹|ふ}いています。",
    155: "もうすぐきれいな{花|はな}が＿＿＿でしょう。",
    156: "お{酒|さけ}が＿＿＿から、ジュースを{飲|の}みます。",
    157: "{赤|あか}い＿＿＿をしている{人|ひと}が{田中|たなか}さんです。",
    158: "{子|こ}どもが{階段|かいだん}から＿＿＿、けがをしました。",
    159: "{壁|かべ}に{大|おお}きなカレンダーを＿＿＿あります。",
    160: "{少々|しょうしょう}お{待|ま}ちください。{今|いま}、お{茶|ちゃ}を＿＿＿ますから。",
    161: "かぜのときは、{無理|むり}をしないで＿＿＿ください。",
    162: "この{辺|へん}はレストランが{多|おお}いので、{夜|よる}も＿＿＿です。",
    163: "かわいがっていた{犬|いぬ}が{死|し}んだので、とても＿＿＿です。",
    164: "この{道|みち}は{車|くるま}があまり{通|とお}らないので、＿＿＿です。",
    165: "この{道|みち}は{車|くるま}が{多|おお}いので、＿＿＿です。",
    166: "{弟|おとうと}は{私|わたし}より{背|せ}が＿＿＿です。",
    167: "もし＿＿＿が{悪|わる}ければ、{来週|らいしゅう}にしましょう。",
    168: "とてもいい{映画|えいが}ですから、＿＿＿{見|み}てください。",
    169: "１{個|こ}２５０{円|えん}ですから、４{個|こ}で＿＿＿１０００{円|えん}です。",
    170: "{春|はる}なのに、{今日|きょう}はまるで{夏|なつ}＿＿＿{暑|あつ}いですね。",
    171: "{会議|かいぎ}の＿＿＿をメールで{社員|しゃいん}に{送|おく}りました。",
    172: "この{料理|りょうり}は＿＿＿{辛|から}いので、{気|き}をつけて{食|た}べてください。",
    173: "{私|わたし}は{毎朝|まいあさ}{新聞|しんぶん}を＿＿＿{読|よ}んでいます。",
    174: "{引|ひ}き{出|だ}しの{中|なか}に{大切|たいせつ}な{書類|しょるい}を＿＿＿あります。",
    175: "{時間|じかん}がありませんから、＿＿＿{歩|ある}きましょう。",
    176: "この{靴|くつ}は{少|すこ}し＿＿＿ので、{歩|ある}きにくいです。",
    177: "{電車|でんしゃ}の{中|なか}で{急|きゅう}に{気分|きぶん}が{悪|わる}くなって、＿＿＿{人|ひと}に{席|せき}を{譲|ゆず}ってもらいました。",
    178: "{明日|あした}は{雨|あめ}が{降|ふ}る＿＿＿ですから、{傘|かさ}を{持|も}って{行|い}きましょう。",
    179: "{先生|せんせい}に{質問|しつもん}されて、{答|こた}えが{分|わ}からなくて＿＿＿。",
    180: "この{町|まち}は{最近|さいきん}{新|あたら}しい{店|みせ}が{増|ふ}えて、とても＿＿＿になりました。",
    181: "パスポートを＿＿＿しまって、とても{困|こま}っています。",
    182: "{水道|すいどう}の{蛇口|じゃぐち}をしっかり＿＿＿ください。",
    183: "この{服|ふく}は＿＿＿ので、{冬|ふゆ}に{着|き}ると{暖|あたた}かいです。",
    184: "{試験|しけん}の{前|まえ}に、{名前|なまえ}を＿＿＿{書|か}いてください。",
    185: "{彼女|かのじょ}はいつも{明|あか}るくて、{誰|だれ}に{対|たい}しても＿＿＿です。",
    186: "{重|おも}い{荷物|にもつ}を{一人|ひとり}で{運|はこ}ぶのは＿＿＿です。",
    187: "あの{角|かど}を{右|みぎ}に＿＿＿と、{郵便局|ゆうびんきょく}があります。",
    188: "お{腹|なか}が{空|す}いたので、＿＿＿{何|なに}か{食|た}べたいです。",
    189: "{今朝|けさ}は{時間|じかん}がなくて、{朝|あさ}ご{飯|はん}を＿＿＿{食|た}べられませんでした。",
    190: "{夜|よる}{遅|おそ}くに{大|おお}きな{音|おと}を{出|だ}して、{近所|きんじょ}の{人|ひと}に＿＿＿をかけました。",
    191: "{熱|ねつ}を＿＿＿から、{薬|くすり}を{飲|の}みました。",
    192: "この{部屋|へや}は{窓|まど}が{小|ちい}さくて、＿＿＿です。",
    193: "{約束|やくそく}の{時間|じかん}を＿＿＿ように、メモしておきましょう。",
    194: "{田中|たなか}さんは{英語|えいご}が＿＿＿{話|はな}せます。",
    195: "この{服|ふく}は{私|わたし}には{少|すこ}し＿＿＿すぎます。",
    196: "{雨|あめ}で{服|ふく}が＿＿＿になってしまいました。",
    197: "{明日|あした}までにこの{書類|しょるい}を＿＿＿してください。",
    198: "{山田|やまだ}さんはとても＿＿＿が{強|つよ}くて、{病気|びょうき}になりません。",
    199: "バスが{遅|おく}れて、{授業|じゅぎょう}に＿＿＿しまいました。",
    200: "{毎日|まいにち}{少|すこ}しずつ{練習|れんしゅう}して、＿＿＿{上手|じょうず}になりましょう。",
}

# Concise Vietnamese meaning of the tested vocabulary item for every question (1..200).
VOCAB_MEANING_VI_MAP: dict[int, str] = {
    1: "lo lắng",
    2: "ước mơ",
    3: "nhất định (lời mời / mong muốn)",
    4: "giải thích",
    5: "cứng",
    6: "rủ, mời",
    7: "xăng-ti-mét (cm)",
    8: "so sánh",
    9: "vắng nhà",
    10: "được tìm thấy",
    11: "chuyển (tàu/xe)",
    12: "thực đơn (menu)",
    13: "tốt nghiệp",
    14: "thi công, công trình",
    15: "làm vỡ (đồ sành sứ/thủy tinh)",
    16: "kiểm tra (check)",
    17: "ý kiến",
    18: "đi đón",
    19: "nhai, cắn",
    20: "trang trí, bày biện",
    21: "làm quen, quen với",
    22: "tạnh (mưa/tuyết)",
    23: "trầm tính, ít nói, ngoan ngoãn",
    24: "thăm người ốm",
    25: "đặt trước (vé/phòng/bàn)",
    26: "nghiêm túc, chăm chỉ",
    27: "làm rơi",
    28: "phong tục, tập quán, thói quen",
    29: "công tắc",
    30: "quyết định",
    31: "đáng tiếc, tiếc nuối",
    32: "tìm kiếm",
    33: "cảm giác, tâm trạng",
    34: "kinh nghiệm, trải nghiệm",
    35: "từ bỏ, dừng lại",
    36: "giúp đỡ",
    37: "lý do",
    38: "ngại ngần, khách sáo",
    39: "hướng dẫn, dẫn lối",
    40: "ôn tập bài đã học",
    41: "đắng",
    42: "nghiêm túc, chăm chỉ",
    43: "dự định, lịch trình",
    44: "thu gom, tập hợp",
    45: "khỏi bệnh, lành vết thương",
    46: "súp, canh",
    47: "tâm trạng, cảm giác trong người",
    48: "bị cháy, bị thiêu rụi",
    49: "khen ngợi",
    50: "ghé qua, tạt qua",
    51: "khô ráo",
    52: "nhiệt tình, miệt mài",
    53: "hứng thú, quan tâm",
    54: "luật lệ, quy tắc",
    55: "chuẩn bị, sửa soạn",
    56: "bàn bạc, trao đổi ý kiến",
    57: "vận chuyển, khuân vác",
    58: "nguy hiểm",
    59: "dừng lại, đỗ (xe)",
    60: "tiền bối, đàn anh/đàn chị",
    61: "kiểm tra (check)",
    62: "hướng dẫn tham quan, dẫn đường",
    63: "xin lỗi",
    64: "béo lên, tăng cân",
    65: "ý tưởng (idea)",
    66: "gửi đi",
    67: "có (mùi / vị / âm thanh)",
    68: "khỏi bệnh hoàn toàn",
    69: "che (ô/dù)",
    70: "cổ họng",
    71: "đông đúc, tắc nghẽn",
    72: "kinh nghiệm, trải nghiệm",
    73: "khảo sát, điều tra ý kiến",
    74: "tiền thuê nhà",
    75: "lên hình, xuất hiện trong ảnh",
    76: "khứ hồi (hai chiều)",
    77: "gói, bọc lại",
    78: "lò vi sóng",
    79: "ý kiến",
    80: "được giao đến, đến nơi",
    81: "quá (giờ), trôi qua",
    82: "đầy đủ, đủ rồi",
    83: "bị mắng, bị la rầy",
    84: "còn lại, thừa lại",
    85: "ngã, rơi xuống",
    86: "quy định, nội quy",
    87: "việc làm thêm",
    88: "cuộc hẹn, lời hứa",
    89: "giao nộp, gửi tới",
    90: "cô đơn, buồn tẻ",
    91: "ân cần, tốt bụng",
    92: "xăng (gasoline)",
    93: "liên lạc, thông báo",
    94: "tra cứu, tìm hiểu",
    95: "bắt đầu",
    96: "ngồi (vào ghế)",
    97: "đơn giản, dễ dàng",
    98: "quà tặng",
    99: "trồng (cây/hoa)",
    100: "chăm sóc",
    101: "hai người cùng nhau",
    102: "bị cảm cúm",
    103: "điện thoại",
    104: "phong bì, bao thư",
    105: "tình trạng (sức khỏe)",
    106: "đèn điện, điện",
    107: "bồn tắm, nhà tắm",
    108: "tiền",
    109: "cây cầu",
    110: "tiền",
    111: "đun sôi (nước)",
    112: "thể thao",
    113: "nhà hàng",
    114: "kính, thủy tinh",
    115: "cà phê",
    116: "bài kiểm tra (test)",
    117: "trung tâm thương mại, bách hóa",
    118: "siêu thị",
    119: "việc làm thêm",
    120: "buổi hòa nhạc",
    121: "mũ, nón",
    122: "răng",
    123: "tìm kiếm, tra tìm",
    124: "che (ô/dù)",
    125: "bàn tay, tay",
    126: "người lạ, người không quen biết",
    127: "kịp giờ",
    128: "mượn",
    129: "mở (cửa/cửa sổ)",
    130: "sự giúp đỡ, chăm sóc",
    131: "ấm áp",
    132: "đắng",
    133: "thú vị, hay",
    134: "yếu ớt",
    135: "tốt bụng, ân cần",
    136: "loãng, mỏng, nhạt",
    137: "mảnh mai, thon nhỏ",
    138: "tối tăm",
    139: "nhất định, chắc chắn (nguyên tắc/nghĩa vụ)",
    140: "vẫn chưa (+ phủ định)",
    141: "lối này, phía này (lịch sự)",
    142: "có lẽ, chắc là",
    143: "mãi mà không (+ phủ định)",
    144: "quả nhiên, đúng như dự đoán",
    145: "tuyệt đối không (+ phủ định)",
    146: "đã ... rồi",
    147: "không ... lắm (+ phủ định)",
    148: "cho dù ... bao nhiêu đi nữa",
    149: "vẫn còn",
    150: "cuối cùng thì cũng",
    151: "trước, đi trước",
    152: "bức tranh",
    153: "con chó",
    154: "gió",
    155: "nở (hoa)",
    156: "không uống được",
    157: "cà vạt",
    158: "ngã, rơi xuống",
    159: "treo (lên tường)",
    160: "pha (trà / cà phê)",
    161: "nghỉ ngơi",
    162: "náo nhiệt, sầm uất",
    163: "đau buồn, buồn bã",
    164: "vắng vẻ, thông thoáng",
    165: "nguy hiểm",
    166: "thấp (chiều cao)",
    167: "điều kiện thuận tiện, lịch trình",
    168: "nhất định (lời khuyên/mời)",
    169: "vừa tròn, đúng vừa vặn",
    170: "hệt như là ...",
    171: "lịch trình dự kiến, kế hoạch",
    172: "khá là, tương đối",
    173: "nhất định, luôn luôn",
    174: "cất giữ, thu dọn vào chỗ",
    175: "vội vã, khẩn trương",
    176: "chật chội (giày/áo)",
    177: "tốt bụng, ân cần",
    178: "chắc chắn là (phán đoán có căn cứ)",
    179: "lúng túng, gặp khó khăn",
    180: "náo nhiệt, sầm uất",
    181: "làm mất, đánh mất",
    182: "đóng lại, khóa chặt (vòi nước)",
    183: "dày dặn",
    184: "rõ ràng, rành mạch",
    185: "tốt bụng, ân cần",
    186: "quá sức, bất khả thi",
    187: "rẽ, quẹo (góc đường)",
    188: "nhanh chóng, mau chóng",
    189: "thong thả, từ tốn",
    190: "sự làm phiền, phiền phức",
    191: "đo (nhiệt độ/kích thước)",
    192: "tối, thiếu ánh sáng",
    193: "quên",
    194: "trôi chảy, lưu loát (ngoại ngữ)",
    195: "lòe loẹt, sặc sỡ",
    196: "ướt sũng",
    197: "photocopy, sao chép",
    198: "cơ thể, thể trạng",
    199: "đi muộn, trễ giờ",
    200: "dần dần, từng chút một",
}


def convert_option_to_kana(option: str) -> str:
    """Converts a Mondai 3 option to pure Hiragana / Katakana."""
    clean = option.strip()
    if not KANJI_CHAR_RE.search(clean):
        return clean
    if clean not in OPTION_KANJI_TO_KANA:
        raise KeyError(f"Missing Hiragana mapping for Kanji option: {clean!r}")
    return OPTION_KANJI_TO_KANA[clean]


def parse_vocab_cell(raw_vocab: str) -> tuple[str, str]:
    """Extracts canonical display form (Kanji when available) and Hiragana/English gloss from the DOCX vocab column."""
    text = raw_vocab.strip()

    # Format A: Full-width parens e.g. "心配（しんぱい）" or "かむ（噛む）"
    m_jp = re.match(r"^(.+?)（(.+?)）$", text)
    if m_jp:
        left = m_jp.group(1).strip()
        right = m_jp.group(2).strip()
        left_has_kanji = bool(KANJI_CHAR_RE.search(left))
        right_has_kanji = bool(KANJI_CHAR_RE.search(right))
        if not left_has_kanji and right_has_kanji:
            # Kana first, Kanji in parens -> normalize to Kanji primary + Kana reading
            return right, left
        return left, right

    # Format B: ASCII parens e.g. "ルール (rule)" or "のど (cổ họng)"
    m_en = re.match(r"^(.+?)\s*\((.+?)\)$", text)
    if m_en:
        left = m_en.group(1).strip()
        right = m_en.group(2).strip()
        # Keep short ASCII loanword hint as reading only when ASCII; Vietnamese hints belong solely in meaning_vi
        if right.isascii():
            return left, right
        return left, ""

    # Format C: Pure Hiragana / expression e.g. "ぜひ", "かぜをひく"
    if text == "かぜをひく":
        return "風邪をひく", "かぜをひく"
    return text, ""


def validate_sentence_furigana(q_num: int, sentence: str, annotated: str) -> None:
    """Strictly validates that annotated furigana reconstructs sentence, keeps blank plain, and covers every Kanji."""
    reconstructed = RUBY_TOKEN_RE.sub(r"\1", annotated)
    assert reconstructed == sentence, f"Q{q_num}: furigana mismatch '{reconstructed}' != '{sentence}'"

    target = "＿＿＿"
    assert target in annotated, f"Q{q_num}: blank target missing in '{annotated}'"
    idx = annotated.index(target)
    before = annotated[:idx]
    after = annotated[idx + len(target):]

    for match in RUBY_TOKEN_RE.finditer(annotated):
        reading = match.group(2)
        assert HIRAGANA_READING_RE.match(reading), f"Q{q_num}: non-Hiragana reading '{reading}' in '{annotated}'"

    rem_before = RUBY_TOKEN_RE.sub("", before)
    rem_after = RUBY_TOKEN_RE.sub("", after)
    leftover = KANJI_CHAR_RE.findall(rem_before) + KANJI_CHAR_RE.findall(rem_after)
    assert not leftover, f"Q{q_num}: unannotated Kanji {leftover} in '{annotated}'"


def parse_docx(docx_path: Path) -> dict:
    """Parses the 200-question JLPT N4 Mondai 3 .docx into a normalized JSON dictionary."""
    with zipfile.ZipFile(docx_path) as archive:
        xml_bytes = archive.read("word/document.xml")

    root = ET.fromstring(xml_bytes)
    body = root.find("w:body", NS)
    if body is None:
        raise ValueError("Invalid DOCX: missing w:body element.")

    children = list(body)
    part_titles_map = {
        1: "Phần 1: Đề thi thật Số 1 (Câu 01–50)",
        2: "Phần 2: Đề thi thật Số 2 (Câu 51–100)",
        3: "Phần 3: Gokaku Dekiru N4 (Câu 101–170)",
        4: "Phần 4: Ôn luyện nâng cao (Câu 171–200)",
    }

    overview_intro = ""
    part_notes: list[str] = []
    closing_advice = ""
    raw_questions: list[dict] = []
    answer_rows: dict[int, dict] = {}

    current_part_num = 0
    idx = 0
    while idx < len(children):
        child = children[idx]
        tag = child.tag.split("}")[-1]

        if tag == "p":
            txt = "".join(t.text or "" for t in child.findall(".//w:t", NS)).strip()
            if not txt:
                idx += 1
                continue

            if txt.startswith("Tài liệu này được kiểm tra"):
                overview_intro = txt
            elif txt.startswith("Mondai 3 chiếm trọn"):
                closing_advice = txt
            elif m_part := re.match(r"^PHẦN\s+(\d+):", txt):
                current_part_num = int(m_part.group(1))
            elif txt.startswith(("Phần 1 gồm", "Phần 2 gồm", "Phần 3 gồm", "Phần 4 gồm")):
                part_notes.append(txt)
            elif m_q := re.match(r"^Câu\s+(\d+)\s*:\s*(.+)$", txt):
                q_num = int(m_q.group(1))
                sentence = m_q.group(2).strip()

                # Read the next non-empty paragraph containing options 1..4
                next_idx = idx + 1
                raw_opt_line = ""
                while next_idx < len(children):
                    if children[next_idx].tag.split("}")[-1] == "p":
                        nt = "".join(t.text or "" for t in children[next_idx].findall(".//w:t", NS)).strip()
                        if nt:
                            raw_opt_line = nt
                            idx = next_idx
                            break
                    next_idx += 1

                parsed_opts = re.findall(r"([1-4])\.\s*(.+?)(?=\s+[1-4]\.\s*|$)", raw_opt_line)
                opt_map = {int(k): v.strip() for k, v in parsed_opts}
                if len(opt_map) != 4:
                    raise ValueError(f"Q{q_num}: expected 4 options, parsed {opt_map} from {raw_opt_line!r}")

                raw_questions.append({
                    "number": q_num,
                    "part": current_part_num,
                    "part_title": part_titles_map[current_part_num],
                    "sentence": sentence,
                    "raw_options": [opt_map[1], opt_map[2], opt_map[3], opt_map[4]],
                })

        elif tag == "tbl":
            rows = child.findall(".//w:tr", NS)
            if not rows:
                idx += 1
                continue
            header = [
                "".join(t.text or "" for t in tc.findall(".//w:t", NS)).strip()
                for tc in rows[0].findall("./w:tc", NS)
            ]
            if header and header[0] == "STT":
                for tr in rows[1:]:
                    cells = [
                        "".join(t.text or "" for t in tc.findall(".//w:t", NS)).strip()
                        for tc in tr.findall("./w:tc", NS)
                    ]
                    if len(cells) >= 5 and cells[0].isdigit():
                        q_num = int(cells[0])
                        answer_rows[q_num] = {
                            "correct_option": int(cells[1]),
                            "vocab_raw": cells[2],
                            "sentence_translation_vi": cells[3],
                            "explanation": cells[4],
                        }

        idx += 1

    if len(raw_questions) != 200 or len(answer_rows) != 200:
        raise ValueError(
            f"Expected 200 questions and 200 answers, got {len(raw_questions)} questions and {len(answer_rows)} answers."
        )

    # Deterministic RNG strictly for balancing Part 4 (Q171-Q200) where DOCX placed all answers at option 1
    part4_rng = random.Random(20261203)
    part4_target_slots = ([1] * 8) + ([2] * 8) + ([3] * 7) + ([4] * 7)
    part4_rng.shuffle(part4_target_slots)

    final_questions: list[dict] = []
    for q in sorted(raw_questions, key=lambda x: x["number"]):
        q_num = q["number"]
        ans = answer_rows[q_num]
        sentence = q["sentence"]
        options_kanji = list(q["raw_options"])
        options_kana = [convert_option_to_kana(o) for o in options_kanji]
        correct_option = ans["correct_option"]

        # Balance Part 4 option positions deterministically so sequential practice is authentic
        if q["part"] == 4:
            target_slot = part4_target_slots[q_num - 171]  # 1..4
            paired = list(zip(options_kana, options_kanji))
            correct_pair = paired[correct_option - 1]
            distractors = [p for i, p in enumerate(paired) if i != (correct_option - 1)]
            part4_rng.shuffle(distractors)
            reordered = distractors[: target_slot - 1] + [correct_pair] + distractors[target_slot - 1 :]
            options_kana = [p[0] for p in reordered]
            options_kanji = [p[1] for p in reordered]
            correct_option = target_slot

        # Strict integrity checks
        assert "＿＿＿" in sentence, f"Q{q_num}: missing blank target ＿＿＿ in {sentence!r}"
        assert len(options_kana) == 4 and len(set(options_kana)) == 4, (
            f"Q{q_num}: duplicate or invalid kana options {options_kana} (from {options_kanji})"
        )
        for opt in options_kana:
            assert not KANJI_CHAR_RE.search(opt), f"Q{q_num}: Kanji leaked into option {opt!r}"
            assert PURE_KANA_OPTION_RE.match(opt), f"Q{q_num}: non-Hiragana/Katakana option {opt!r}"
        assert 1 <= correct_option <= 4, f"Q{q_num}: invalid correct_option {correct_option}"

        furigana_sentence = SENTENCE_FURIGANA_MAP.get(q_num)
        assert furigana_sentence is not None, f"Q{q_num}: missing sentence_furigana"
        validate_sentence_furigana(q_num, sentence, furigana_sentence)

        meaning_vi = VOCAB_MEANING_VI_MAP.get(q_num, "").strip()
        assert meaning_vi, f"Q{q_num}: missing meaning_vi"

        kanji_word, reading = parse_vocab_cell(ans["vocab_raw"])
        sentence_translation_vi = ans["sentence_translation_vi"].strip()
        assert sentence_translation_vi, f"Q{q_num}: missing sentence_translation_vi"

        final_questions.append({
            "number": q_num,
            "part": q["part"],
            "part_title": q["part_title"],
            "mondai": 3,
            "mondai_label": "Mondai 3: Điền từ theo ngữ cảnh",
            "sentence": sentence,
            "sentence_furigana": furigana_sentence,
            "sentence_translation_vi": sentence_translation_vi,
            "target": "＿＿＿",
            "options": options_kana,
            "options_kanji": options_kanji,
            "correct_option": correct_option,
            "kanji": kanji_word,
            "reading": reading,
            "han_viet": "",
            "meaning_vi": meaning_vi,
            "explanation": ans["explanation"].strip(),
        })

    # Build parts metadata summary
    parts_summary: list[dict] = []
    for p_num in sorted(part_titles_map.keys()):
        p_qs = [x for x in final_questions if x["part"] == p_num]
        parts_summary.append({
            "part": p_num,
            "title": part_titles_map[p_num],
            "question_start": p_qs[0]["number"],
            "question_end": p_qs[-1]["number"],
            "total_questions": len(p_qs),
            "mondai_1_count": 0,
            "mondai_2_count": 0,
            "mondai_3_count": len(p_qs),
        })

    tips_list = list(part_notes)
    if closing_advice:
        tips_list.append(closing_advice)

    return {
        "code": "jlpt-n4-mondai3-200",
        "title": "Tổng ôn 200 câu Từ vựng JLPT N4 — Mondai 3",
        "subtitle": "Trọng tâm Mondai 3 (文脈規定 — Điền từ theo ngữ cảnh, đáp án Hiragana/Katakana) — Học cùng Minchan",
        "level": "N4",
        "category": "Từ vựng • Mondai 3",
        "source": "Học cùng Minchan",
        "total_questions": len(final_questions),
        "study_tips": {
            "heading": "Hướng dẫn ôn luyện Mondai 3 (文脈規定) — Học cùng Minchan",
            "intro": overview_intro,
            "tips": tips_list,
        },
        "parts": parts_summary,
        "questions": final_questions,
    }


def main() -> None:
    repo_root = Path(__file__).resolve().parents[2]
    docx_path = repo_root / "CrawData" / "nihongo" / "tong-on-200-cau-tu-vung-mondai3-jlpt-n4.docx"
    craw_out = repo_root / "CrawData" / "nihongo" / "jlpt_n4_mondai3_200.json"
    seed_out = repo_root / "Source" / "Data" / "Seed" / "jlpt_n4_mondai3_200.json"

    dataset = parse_docx(docx_path)
    json_text = json.dumps(dataset, ensure_ascii=False, indent=2) + "\n"

    craw_out.write_text(json_text, encoding="utf-8")
    seed_out.parent.mkdir(parents=True, exist_ok=True)
    seed_out.write_text(json_text, encoding="utf-8")

    p4_dist = {i: sum(1 for q in dataset["questions"] if q["part"] == 4 and q["correct_option"] == i) for i in range(1, 5)}
    print(f"Successfully converted {dataset['total_questions']} Mondai 3 questions across {len(dataset['parts'])} parts.")
    print(f"  - Part 4 balanced answer distribution: {p4_dist}")
    print(f"  - Zero Kanji in all 800 answer choices: VERIFIED")
    print(f"  - Full sentence furigana (200/200): VERIFIED")
    print(f"  - Saved: {craw_out}")
    print(f"  - Saved: {seed_out}")


if __name__ == "__main__":
    main()
