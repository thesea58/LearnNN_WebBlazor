#!/usr/bin/env python3
"""
Converts CrawData/nihongo/tong-on-200-cau-kanji-jlpt-n4.docx into a structured,
validated UTF-8 JSON dataset for LearnNN's JLPT practice module.

Outputs:
  1. CrawData/nihongo/jlpt_n4_kanji_200.json
  2. Source/Data/Seed/jlpt_n4_kanji_200.json
"""

from __future__ import annotations

import json
import re
import sys
import zipfile
import xml.etree.ElementTree as ET
from pathlib import Path

sys.stdout.reconfigure(encoding="utf-8")

W_NS = "http://schemas.openxmlformats.org/wordprocessingml/2006/main"
NS = {"w": W_NS}

# Known errata audited directly against the source .docx (see conversion report):
# - Q56 uses Japanese corner brackets 【ちょっと待って】 instead of underline on 待って.
# - Q116 answer table says "Đ/án: 2" (あるき) even though target is 働き (はたらき = option 4).
# - Q103, Q157, Q169 contain a duplicated choice string; replace the duplicate distractor cleanly.
OPTION_ERRATA_FIXES: dict[int, dict[int, str]] = {
    103: {3: "おあねさん"},  # Was duplicate of option 1 ("おねさん"); correct is 2 ("おねえさん")
    157: {2: "しいあい"},    # Was duplicate of correct option 1 ("しあい")
    169: {4: "かいしょう"},  # Was duplicate of correct option 1 ("かいじょう")
}

CORRECT_OPTION_FIXES: dict[int, int] = {
    116: 4,  # 働き -> はたらき is option 4 (source table typo wrote 2)
}

# Contextually verified Furigana ({Kanji|hiragana}) strictly for NON-TARGET Kanji words in each sentence.
# Target words are intentionally left plain so Mondai 1 readings are never spoiled.
SENTENCE_FURIGANA_MAP: dict[int, str] = {
    1: "この{仕事|しごと}は自分でやります。",
    2: "{週末|しゅうまつ}に旅館に{泊|と}まりました。",
    3: "{今日|きょう}は特別な{日|ひ}です。",
    4: "{旅行|りょこう}の{日程|にってい}が決まりました。",
    5: "{研究|けんきゅう}が{順調|じゅんちょう}に進む。",
    6: "{重|おも}い{荷物|にもつ}をトラックで運ぶ。",
    7: "{成田|なりた}空港に{飛行機|ひこうき}が{着|つ}いた。",
    8: "{風邪|かぜ}をひいて{体|からだ}が弱い。",
    9: "{書類|しょるい}に住所を{書|か}いてください。",
    10: "{道|みち}に{大|おお}きな石がある。",
    11: "{日本|にほん}でいい経験ができた。",
    12: "店員にサイズを{聞|き}きました。",
    13: "お{昼|ひる}に食堂でご{飯|はん}を{食|た}べます。",
    14: "{船|ふね}が港を{出発|しゅっぱつ}した。",
    15: "{図書館|としょかん}で小説を{借|か}りました。",
    16: "{毎日|まいにち}{日本語|にほんご}で日記をつけます。",
    17: "夕方から{雨|あめ}が{降|ふ}り{始|はじ}めました。",
    18: "{紅葉|こうよう}がきれいな秋になった。",
    19: "この{料理|りょうり}はいい味がする。",
    20: "世界{中|じゅう}を{旅行|りょこう}したいです。",
    21: "{将来|しょうらい}のことをよく考える。",
    22: "お{金|かね}が足りないから{買|か}えない。",
    23: "{健康|けんこう}のために体を{動|うご}かそう。",
    24: "今度の{日曜日|にちようび}に{遊|あそ}びに{行|い}こう。",
    25: "デパートの営業{時間|じかん}は9{時|じ}までです。",
    26: "{空|そら}に{白|しろ}い雲が{浮|う}かんでいる。",
    27: "{私|わたし}の近所には{公園|こうえん}がある。",
    28: "{私|わたし}の姉は{東京|とうきょう}で{働|はたら}いています。",
    29: "{庭|にわ}で{花|はな}を育てるのが{好|す}きです。",
    30: "{父|ちち}は{工場|こうじょう}で働きます。",
    31: "{先生|せんせい}が{文法|ぶんぽう}をせつめいしてくれた。",
    32: "{毎朝|まいあさ}7{時|じ}におきます。",
    33: "{家|いえ}から{学校|がっこう}までとおいです。",
    34: "{毎日|まいにち}{新鮮|しんせん}なやさいを{食|た}べます。",
    35: "{目|め}をとじて{音楽|おんがく}を{聞|き}く。",
    36: "{子供|こども}を{大切|たいせつ}にそだてる。",
    37: "あおい{空|そら}が{広|ひろ}がっている。",
    38: "{会議|かいぎ}のばしょを{確認|かくにん}する。",
    39: "{駅|えき}まであるいて{行|い}きました。",
    40: "{地下鉄|ちかてつ}はとてもべんりです。",
    41: "{雨|あめ}で{服|ふく}がぬれてしまった。",
    42: "{冬|ふゆ}になると{山|やま}にゆきが{降|ふ}る。",
    43: "{熱|ねつ}があるのでくすりを{飲|の}みました。",
    44: "{今朝|けさ}は9{時|じ}におきました。",
    45: "だんせい{用|よう}の{服|ふく}を{探|さが}しています。",
    46: "ボタンをおせばドアが{開|あ}きます。",
    47: "{家族|かぞく}に{荷物|にもつ}をおくります。",
    48: "{車|くるま}のうんてんが{上手|じょうず}です。",
    49: "{公園|こうえん}にみどりがたくさんあります。",
    50: "ばんごはんは{何|なに}を{食|た}べますか。",
    51: "{痛|いた}いところを指でさしてください。",
    52: "{夏休|なつやす}みに{北海道|ほっかいどう}へ旅行します。",
    53: "{時間|じかん}がありませんから急いでください。",
    54: "{自動車|じどうしゃ}の工場を{見学|けんがく}しました。",
    55: "{私|わたし}の妹は{中学生|ちゅうがくせい}です。",
    56: "すみません、ちょっと待ってください。",
    57: "{兄|あに}は{体|からだ}がとても強いです。",
    58: "{切符|きっぷ}の{買|か}い{方|かた}を駅員に{聞|き}いた。",
    59: "{病気|びょうき}になったので医者に{行|い}きました。",
    60: "{昨日|きのう}のパーティーはとても楽しいでした。",
    61: "{日本語|にほんご}{学校|がっこう}で{漢字|かんじ}を習っています。",
    62: "このパソコンはとても軽いです。",
    63: "スーパーで食料品を{買|か}いました。",
    64: "{朝|あさ}{起|お}きて{冷|つめ}たい{水|みず}で顔を{洗|あら}います。",
    65: "テレビの{天気|てんき}予報を{見|み}ました。",
    66: "{写真|しゃしん}を{撮|と}るから動くな。",
    67: "{子供|こども}の世話をするのは{大変|たいへん}です。",
    68: "{次|つぎ}の{駅|えき}で特急{電車|でんしゃ}に{乗|の}り{換|か}える。",
    69: "このスープは{少|すこ}し{変|へん}な味がする。",
    70: "{駅|えき}まで{遠|とお}いので{少|すこ}し不便です。",
    71: "ハサミで{紙|かみ}を切ってください。",
    72: "{日曜日|にちようび}の以外は{毎日|まいにち}{営業|えいぎょう}しています。",
    73: "{空|そら}が{暗|くら}くなって{黒|くろ}い雲が{出|で}てきた。",
    74: "この{電車|でんしゃ}は急行ですから{止|と}まりません。",
    75: "ここで{写真|しゃしん}を写さないでください。",
    76: "{計画|けいかく}に反対する{人|ひと}はいません。",
    77: "この{部屋|へや}には8{人|にん}以上{入|はい}れません。",
    78: "{私|わたし}の{家|いえ}は{学校|がっこう}からとても近いです。",
    79: "{明日|あした}は都合が{悪|わる}いです。",
    80: "ドアを{手前|てまえ}に引いて{開|あ}けてください。",
    81: "みんなの{意見|いけん}にはんたいしました。",
    82: "{教科書|きょうかしょ}の10ページをひらいてください。",
    83: "{田中|たなか}さんはあかい{車|くるま}に{乗|の}っています。",
    84: "{遅刻|ちこく}しそうなのではしって{行|い}きました。",
    85: "{部屋|へや}がくらいので{電気|でんき}をつけました。",
    86: "{体|からだ}にいいのでやさいをたくさん{食|た}べます。",
    87: "{昨日|きのう}の{夜|よる}は{面白|おもしろ}いえいがを{見|み}ました。",
    88: "{夏休|なつやす}みに{海|うみ}でおよぎます。",
    89: "おもちゃのうりばは3{階|がい}にあります。",
    90: "{今日|きょう}の{授業|じゅぎょう}はこれでおわりです。",
    91: "{休|やす}み{時間|じかん}にきょうしつで{話|はな}しました。",
    92: "この{仕事|しごと}のかかりの{人|ひと}は{誰|だれ}ですか。",
    93: "くろいペンで{名前|なまえ}を{書|か}いてください。",
    94: "{旅行|りょこう}のけいかくを{立|た}てています。",
    95: "{病院|びょういん}でいしゃの{診察|しんさつ}を{受|う}けました。",
    96: "よる{遅|おそ}くまで{勉強|べんきょう}しました。",
    97: "{傘|かさ}を{忘|わす}れたので{友達|ともだち}にかしてもらった。",
    98: "{来週|らいしゅう}は{日本語|にほんご}のしけんがあります。",
    99: "{雪|ゆき}のようにしろいシャツを{着|き}ている。",
    100: "{大学|だいがく}のしょくどうでランチを{食|た}べます。",
    101: "あそこにいる女性は{先生|せんせい}です。",
    102: "{先生|せんせい}から{生|い}け{花|ばな}を習う。",
    103: "{田中|たなか}さんのお姉さんは{親切|しんせつ}です。",
    104: "バスは{定刻|ていこく}に出発しました。",
    105: "{質問|しつもん}によく答えてください。",
    106: "{彼女|かのじょ}はとても{美|うつく}しい心を{持|も}っている。",
    107: "{教科書|きょうかしょ}の最後のページを{開|ひら}いてください。",
    108: "この{道|みち}をまっすぐ{行|い}くと{少|すこ}し遠いです。",
    109: "{北海道|ほっかいどう}の冬はとても{寒|さむ}いです。",
    110: "{明日|あした}の{授業|じゅぎょう}の{漢字|かんじ}を予習します。",
    111: "今度の{日曜日|にちようび}に{国|くに}へ{帰|かえ}ります。",
    112: "{山道|やまみち}では{落|お}ちてくる石に{注意|ちゅうい}してください。",
    113: "この{工場|こうじょう}では{自動車|じどうしゃ}を生産している。",
    114: "この{問題|もんだい}は自分で{考|かんが}えて{解|と}きました。",
    115: "{大学|だいがく}を{卒業|そつぎょう}して社会{人|じん}になりました。",
    116: "{昼間|ひるま}はアルバイトで働きながら{勉強|べんきょう}する。",
    117: "{駅|えき}の{近|ちか}くに{新|あたら}しい店ができました。",
    118: "{重|おも}い荷物を{運|はこ}ぶのを{手伝|てつだ}ってください。",
    119: "{手紙|てがみ}に{友達|ともだち}の住所を{書|か}きました。",
    120: "{事故|じこ}で{電車|でんしゃ}が30{分|ぷん}遅れて{到着|とうちゃく}した。",
    121: "{田中|たなか}さんのお{兄|にい}さんは有名な{歌手|かしゅ}です。",
    122: "{私|わたし}は去年{日本|にほん}に{来|き}ました。",
    123: "{東京|とうきょう}に5{年間|ねんかん}住んでいました。",
    124: "{時間|じかん}が短いので{急|いそ}ぎましょう。",
    125: "{今日|きょう}は特別に{宿題|しゅくだい}がありません。",
    126: "{母|はは}は台所で{料理|りょうり}を{作|つく}っています。",
    127: "{夏休|なつやす}みに{長|なが}い小説を{読|よ}みました。",
    128: "このカバンはとても軽いので{便利|べんり}です。",
    129: "夏休みに{家族|かぞく}で{海|うみ}へ{行|い}きました。",
    130: "{私|わたし}の{将来|しょうらい}の夢は{医者|いしゃ}になることです。",
    131: "{寒|さむ}いですから{窓|まど}をしめてください。",
    132: "{駅員|えきいん}さんはとてもしんせつでした。",
    133: "{週末|しゅうまつ}に{友達|ともだち}とえいがを{見|み}に{行|い}きます。",
    134: "{母|はは}のために{料理|りょうり}をつくってあげました。",
    135: "{健康|けんこう}のために{毎日|まいにち}うんどうします。",
    136: "{空|そら}をたくさんのとりが{飛|と}んでいる。",
    137: "{駅|えき}の{前|まえ}で{友達|ともだち}を30{分|ぷん}まちます。",
    138: "{私|わたし}のあには{会社員|かいしゃいん}をしています。",
    139: "{大|おお}きなこうじょうで{車|くるま}を{作|つく}っています。",
    140: "{風邪|かぜ}で{体|からだ}がよわい{状態|じょうたい}です。",
    141: "{留学|りゅうがく}して{素晴|すば}らしいけいけんができた。",
    142: "この{部屋|へや}は{窓|まど}が{大|おお}きくてあかるいです。",
    143: "このリンゴは{甘|あま}いあじがする。",
    144: "テストの{時間|じかん}がおわりました。",
    145: "{明日|あした}はいいてんきになりそうです。",
    146: "{手紙|てがみ}に84{円|えん}のきってを{貼|は}りました。",
    147: "{富士山|ふじさん}に{白|しろ}いゆきが{積|つ}もっている。",
    148: "{祖父母|そふぼ}は{静|しず}かなむらに{住|す}んでいます。",
    149: "このみちをまっすぐ{行|い}ってください。",
    150: "{遅刻|ちこく}しそうなのでいそいで{駅|えき}へ{走|はし}った。",
    151: "このエレベーターは8{人|にん}以上{乗|の}れません。",
    152: "{風邪|かぜ}をひいて頭が{痛|いた}いです。",
    153: "これは{私|わたし}にとってとても大切な{物|もの}です。",
    154: "ノートにメモする紙を1{枚|まい}ください。",
    155: "{隣|となり}の県へドライブに{行|い}きました。",
    156: "テレビの音をもう{少|すこ}し{小|ちい}さくしてください。",
    157: "{昨日|きのう}のサッカーの試合を{見|み}ましたか。",
    158: "{何|なに}か{他|ほか}の意見はありますか。",
    159: "{私|わたし}の{家|いえ}の近所にスーパーがあります。",
    160: "{遠|とお}くに{小|ちい}さな光が{見|み}えました。",
    161: "{昨日|きのう}とても{面白|おもしろ}い映画を{見|み}ました。",
    162: "{包丁|ほうちょう}で指を{切|き}ってしまいました。",
    163: "{田中|たなか}さんはとてもきれいな声で{歌|うた}う。",
    164: "{明日|あした}は{少|すこ}し都合が{悪|わる}いです。",
    165: "{木|き}の{上|うえ}に{小|ちい}さな鳥がとまっています。",
    166: "{今年|ことし}の夏は{友達|ともだち}と{山|やま}へ{登|のぼ}りました。",
    167: "{大|おお}きな台風が{近|ちか}づいています。",
    168: "これは{母|はは}からもらった{大切|たいせつ}な物です。",
    169: "{結婚式|けっこんしき}の会場を{探|さが}しています。",
    170: "病気で{学校|がっこう}を{3日間|みっかかん}{休|やす}みました。",
    171: "{今日|きょう}はとても{強|つよ}い風が{吹|ふ}いている。",
    172: "デパートで{新|あたら}しい洋服を{買|か}いました。",
    173: "{山|やま}の{上|うえ}は空気がとてもきれいです。",
    174: "{今日|きょう}の仕事は8{時|じ}に{終|お}わります。",
    175: "その{件|けん}については別の{機会|きかい}に{話|はな}そう。",
    176: "{来年|らいねん}の{旅行|りょこう}の計画を{立|た}てています。",
    177: "{車|くるま}が{多|おお}い{通|とお}りでは注意してください。",
    178: "この{荷物|にもつ}は{一人|ひとり}では{持|も}てないほど重い。",
    179: "{今年|ことし}の冬はスキーに{行|い}きたいです。",
    180: "{新|あたら}しい{研究|けんきゅう}を始めました。",
    181: "レストランのてんいんに{注文|ちゅうもん}しました。",
    182: "{写真|しゃしん}を{撮|と}りますからうごかないでください。",
    183: "{今日|きょう}はとてもあついですね。",
    184: "{京都|きょうと}の{有名|ゆうめい}なりょかんに{泊|と}まりたい。",
    185: "ここから{駅|えき}まではかなりとおいです。",
    186: "{駅|えき}の{前|まえ}に9{時|じ}にあつまってください。",
    187: "{昨日|きのう}のパーティーはとてもたのしかったです。",
    188: "{彼女|かのじょ}はあかいスカートをはいている。",
    189: "こんばん{用事|ようじ}があるので{早|はや}く{帰|かえ}ります。",
    190: "{先生|せんせい}の{電話|でんわ}{番号|ばんごう}をおしえてください。",
    191: "{病院|びょういん}で{風邪|かぜ}のくすりをもらいました。",
    192: "このアパートの{部屋|へや}はとてもひろいです。",
    193: "{電車|でんしゃ}がまもなく{駅|えき}について{止|と}まります。",
    194: "あそこで{話|はな}しているじょせいは{誰|だれ}ですか。",
    195: "{机|つくえ}を{隣|となり}の{部屋|へや}へはこんでください。",
    196: "{夏|なつ}は{朝|あさ}5{時|じ}{頃|ごろ}になるともうあかるいです。",
    197: "{試験|しけん}まであと2しゅうかんしかありません。",
    198: "この{道路|どうろ}はたくさんの{車|くるま}がとおっています。",
    199: "{兄|あに}は{力|ちから}がとてもつよいです。",
    200: "ベランダでトマトをたくさんそだてています。",
}

# Natural, context-accurate Vietnamese translations of each full JLPT exam sentence.
SENTENCE_TRANSLATION_VI_MAP: dict[int, str] = {
    1: "Công việc này tôi sẽ tự mình làm.",
    2: "Cuối tuần tôi đã nghỉ trọ tại khách sạn kiểu Nhật.",
    3: "Hôm nay là một ngày đặc biệt.",
    4: "Lịch trình chuyến du lịch đã được quyết định.",
    5: "Nghiên cứu đang tiến triển thuận lợi.",
    6: "Vận chuyển hành lý nặng bằng xe tải.",
    7: "Máy bay đã hạ cánh xuống sân bay Narita.",
    8: "Bị cảm lạnh nên cơ thể yếu đi.",
    9: "Hãy viết địa chỉ vào giấy tờ.",
    10: "Trên đường có một hòn đá lớn.",
    11: "Tôi đã có được trải nghiệm tốt đẹp ở Nhật Bản.",
    12: "Tôi đã hỏi nhân viên cửa hàng về kích cỡ.",
    13: "Buổi trưa tôi ăn cơm ở nhà ăn.",
    14: "Con tàu đã rời cảng xuất phát.",
    15: "Tôi đã mượn tiểu thuyết ở thư viện.",
    16: "Mỗi ngày tôi đều viết nhật ký bằng tiếng Nhật.",
    17: "Trời đã bắt đầu đổ mưa từ chiều tối.",
    18: "Đã sang mùa thu với lá đỏ tuyệt đẹp.",
    19: "Món ăn này có hương vị rất ngon.",
    20: "Tôi muốn đi du lịch vòng quanh thế giới.",
    21: "Suy nghĩ thật kỹ về chuyện tương lai.",
    22: "Vì không đủ tiền nên không thể mua được.",
    23: "Hãy vận động cơ thể vì sức khỏe nào.",
    24: "Chủ nhật tới hãy cùng đi chơi nhé.",
    25: "Giờ mở cửa kinh doanh của trung tâm thương mại là đến 9 giờ.",
    26: "Trên bầu trời có những đám mây trắng đang trôi lơ lửng.",
    27: "Ở khu vực gần nhà tôi có một công viên.",
    28: "Chị gái tôi đang làm việc ở Tokyo.",
    29: "Tôi thích trồng và chăm sóc hoa ở trong vườn.",
    30: "Bố tôi làm việc ở nhà máy.",
    31: "Thầy/cô giáo đã giải thích ngữ pháp cho tôi.",
    32: "Mỗi sáng tôi thức dậy lúc 7 giờ.",
    33: "Từ nhà đến trường thì khá xa.",
    34: "Mỗi ngày tôi đều ăn rau củ tươi ngon.",
    35: "Nhắm mắt lại và lắng nghe âm nhạc.",
    36: "Nuôi dạy con cái một cách trân trọng, chu đáo.",
    37: "Bầu trời xanh đang trải rộng ra.",
    38: "Xác nhận địa điểm tổ chức cuộc họp.",
    39: "Tôi đã đi bộ đến nhà ga.",
    40: "Tàu điện ngầm thì rất tiện lợi.",
    41: "Quần áo đã bị ướt mất vì trời mưa.",
    42: "Hễ đến mùa đông thì tuyết lại rơi trên núi.",
    43: "Vì bị sốt nên tôi đã uống thuốc.",
    44: "Sáng nay tôi thức dậy lúc 9 giờ.",
    45: "Tôi đang tìm quần áo dành cho nam giới.",
    46: "Nếu nhấn nút thì cửa sẽ mở ra.",
    47: "Tôi gửi hành lý cho gia đình.",
    48: "Lái xe ô tô rất giỏi.",
    49: "Trong công viên có rất nhiều cây xanh.",
    50: "Bữa tối bạn sẽ ăn gì vậy?",
    51: "Hãy dùng ngón tay chỉ vào chỗ bị đau.",
    52: "Kỳ nghỉ hè tôi sẽ đi du lịch đến Hokkaido.",
    53: "Vì không còn thời gian nên hãy nhanh lên.",
    54: "Tôi đã đi tham quan nhà máy sản xuất ô tô.",
    55: "Em gái tôi là học sinh trung học cơ sở.",
    56: "Xin lỗi, vui lòng chờ một chút.",
    57: "Anh trai tôi có cơ thể rất khỏe mạnh.",
    58: "Tôi đã hỏi nhân viên nhà ga cách mua vé.",
    59: "Vì bị ốm nên tôi đã đi khám bác sĩ.",
    60: "Bữa tiệc hôm qua đã rất vui.",
    61: "Tôi đang học chữ Hán tại trường tiếng Nhật.",
    62: "Chiếc máy tính xách tay này rất nhẹ.",
    63: "Tôi đã mua thực phẩm ở siêu thị.",
    64: "Sáng ngủ dậy tôi rửa mặt bằng nước lạnh.",
    65: "Tôi đã xem dự báo thời tiết trên TV.",
    66: "Sắp chụp ảnh rồi nên đừng cử động nhé.",
    67: "Việc chăm sóc con nhỏ thật vất vả.",
    68: "Đổi sang tàu điện tốc hành đặc biệt ở ga tiếp theo.",
    69: "Món súp này có vị hơi lạ một chút.",
    70: "Vì đường ra ga xa nên hơi bất tiện một chút.",
    71: "Hãy dùng kéo cắt tờ giấy.",
    72: "Ngoại trừ Chủ nhật thì ngày nào cũng mở cửa kinh doanh.",
    73: "Bầu trời tối sầm lại và mây đen kéo đến.",
    74: "Chuyến tàu này là tàu tốc hành nên không dừng lại.",
    75: "Xin đừng chụp ảnh ở đây.",
    76: "Không có ai phản đối kế hoạch này cả.",
    77: "Căn phòng này không thể vào từ 8 người trở lên.",
    78: "Nhà tôi ở rất gần trường học.",
    79: "Ngày mai tôi không tiện (bận việc).",
    80: "Hãy kéo cửa về phía mình để mở.",
    81: "Tôi đã phản đối ý kiến của mọi người.",
    82: "Hãy mở trang 10 của sách giáo khoa.",
    83: "Anh/chị Tanaka đang đi một chiếc xe ô tô màu đỏ.",
    84: "Vì sắp muộn giờ nên tôi đã chạy đi.",
    85: "Vì phòng tối nên tôi đã bật điện lên.",
    86: "Vì tốt cho sức khỏe nên tôi ăn rất nhiều rau.",
    87: "Tối hôm qua tôi đã xem một bộ phim rất hay.",
    88: "Kỳ nghỉ hè tôi đi bơi ở biển.",
    89: "Quầy bán đồ chơi nằm ở tầng 3.",
    90: "Buổi học hôm nay kết thúc tại đây.",
    91: "Vào giờ giải lao tôi đã nói chuyện trong lớp học.",
    92: "Người phụ trách công việc này là ai vậy?",
    93: "Hãy viết tên bằng bút màu đen.",
    94: "Tôi đang lập kế hoạch cho chuyến du lịch.",
    95: "Tôi đã được bác sĩ khám bệnh ở bệnh viện.",
    96: "Tôi đã học bài đến tận đêm khuya.",
    97: "Vì quên mang ô nên tôi đã được bạn cho mượn.",
    98: "Tuần sau sẽ có kỳ thi tiếng Nhật.",
    99: "Đang mặc một chiếc áo sơ mi trắng như tuyết.",
    100: "Tôi ăn bữa trưa ở nhà ăn của trường đại học.",
    101: "Người phụ nữ đang ở đằng kia là giáo viên.",
    102: "Học nghệ thuật cắm hoa Ikebana từ thầy/cô giáo.",
    103: "Chị gái của anh/chị Tanaka rất tốt bụng.",
    104: "Xe buýt đã khởi hành đúng giờ quy định.",
    105: "Hãy trả lời câu hỏi một cách cẩn thận.",
    106: "Cô ấy có một trái tim vô cùng nhân hậu, tốt đẹp.",
    107: "Hãy mở trang cuối cùng của sách giáo khoa.",
    108: "Nếu đi thẳng con đường này thì hơi xa một chút.",
    109: "Mùa đông ở Hokkaido rất lạnh.",
    110: "Tôi chuẩn bị trước phần chữ Hán cho buổi học ngày mai.",
    111: "Chủ nhật tới tôi sẽ về nước.",
    112: "Trên đường núi hãy chú ý đá lở rơi xuống.",
    113: "Tại nhà máy này đang sản xuất xe ô tô.",
    114: "Vấn đề này tôi đã tự mình suy nghĩ và giải ra.",
    115: "Tôi đã tốt nghiệp đại học và trở thành người đi làm.",
    116: "Ban ngày vừa đi làm thêm vừa học tập.",
    117: "Gần nhà ga mới mở một cửa hàng mới.",
    118: "Hãy giúp tôi khiêng hành lý nặng này với.",
    119: "Tôi đã viết địa chỉ của bạn lên bức thư.",
    120: "Do tai nạn nên tàu điện đã đến muộn 30 phút.",
    121: "Anh trai của anh/chị Tanaka là một ca sĩ nổi tiếng.",
    122: "Năm ngoái tôi đã đến Nhật Bản.",
    123: "Tôi đã từng sống ở Tokyo trong 5 năm.",
    124: "Vì thời gian ngắn nên chúng ta hãy nhanh lên nào.",
    125: "Hôm nay đặc biệt không có bài tập về nhà.",
    126: "Mẹ tôi đang nấu ăn trong nhà bếp.",
    127: "Kỳ nghỉ hè tôi đã đọc một cuốn tiểu thuyết dài.",
    128: "Chiếc cặp này rất nhẹ nên rất tiện lợi.",
    129: "Kỳ nghỉ hè tôi đã đi biển cùng gia đình.",
    130: "Ước mơ tương lai của tôi là trở thành bác sĩ.",
    131: "Vì trời lạnh nên hãy đóng cửa sổ lại.",
    132: "Nhân viên nhà ga đã rất nhiệt tình, tốt bụng.",
    133: "Cuối tuần tôi sẽ đi xem phim cùng bạn.",
    134: "Tôi đã nấu ăn cho mẹ.",
    135: "Mỗi ngày tôi đều tập thể dục vì sức khỏe.",
    136: "Có rất nhiều chim đang bay trên bầu trời.",
    137: "Tôi chờ bạn 30 phút ở trước nhà ga.",
    138: "Anh trai tôi đang làm nhân viên công ty.",
    139: "Họ đang sản xuất ô tô trong một nhà máy lớn.",
    140: "Do bị cảm nên cơ thể đang trong tình trạng yếu.",
    141: "Đi du học giúp tôi có được trải nghiệm tuyệt vời.",
    142: "Căn phòng này có cửa sổ lớn nên rất sáng sủa.",
    143: "Quả táo này có vị ngọt.",
    144: "Đã hết giờ làm bài kiểm tra.",
    145: "Ngày mai có vẻ thời tiết sẽ đẹp.",
    146: "Tôi đã dán con tem 84 yên lên bức thư.",
    147: "Tuyết trắng đang phủ dày trên núi Phú Sĩ.",
    148: "Ông bà tôi đang sống ở một ngôi làng yên tĩnh.",
    149: "Xin hãy đi thẳng theo con đường này.",
    150: "Vì sắp trễ giờ nên tôi vội vã chạy ra nhà ga.",
    151: "Thang máy này không chở được từ 8 người trở lên.",
    152: "Tôi bị cảm nên đau đầu.",
    153: "Đối với tôi, đây là một món đồ vô cùng quan trọng.",
    154: "Cho tôi xin 1 tờ giấy để ghi chú vào sổ.",
    155: "Tôi đã đi lái xe dạo chơi sang tỉnh bên cạnh.",
    156: "Hãy vặn nhỏ tiếng TV xuống thêm một chút.",
    157: "Bạn có xem trận đấu bóng đá hôm qua không?",
    158: "Có ai có ý kiến nào khác nữa không?",
    159: "Ở gần nhà tôi có một siêu thị.",
    160: "Tôi đã nhìn thấy một ánh sáng nhỏ ở đằng xa.",
    161: "Hôm qua tôi đã xem một bộ phim rất thú vị.",
    162: "Tôi lỡ dùng dao làm bếp cắt vào ngón tay mất rồi.",
    163: "Anh/chị Tanaka hát bằng một giọng rất hay.",
    164: "Ngày mai tôi hơi bận một chút.",
    165: "Trên cây có một chú chim nhỏ đang đậu.",
    166: "Mùa hè năm nay tôi đã leo núi cùng bạn bè.",
    167: "Một cơn bão lớn đang tiến đến gần.",
    168: "Đây là món đồ quý giá tôi được mẹ tặng.",
    169: "Tôi đang tìm địa điểm tổ chức lễ cưới.",
    170: "Tôi đã nghỉ học 3 ngày vì bị ốm.",
    171: "Hôm nay có cơn gió rất mạnh đang thổi.",
    172: "Tôi đã mua quần áo kiểu Tây mới ở trung tâm thương mại.",
    173: "Không khí trên đỉnh núi rất trong lành.",
    174: "Công việc hôm nay sẽ kết thúc lúc 8 giờ.",
    175: "Về chuyện đó thì để dịp khác chúng ta nói nhé.",
    176: "Tôi đang lên kế hoạch du lịch cho năm sau.",
    177: "Hãy cẩn thận ở những con phố có nhiều xe cộ qua lại.",
    178: "Hành lý này nặng đến mức một mình không thể bê nổi.",
    179: "Mùa đông năm nay tôi muốn đi trượt tuyết.",
    180: "Tôi đã bắt đầu một nghiên cứu mới.",
    181: "Tôi đã gọi món với nhân viên nhà hàng.",
    182: "Tôi sắp chụp ảnh rồi nên xin đừng cử động.",
    183: "Hôm nay trời nóng quá nhỉ.",
    184: "Tôi muốn nghỉ trọ ở một khách sạn kiểu Nhật nổi tiếng tại Kyoto.",
    185: "Từ đây đến nhà ga thì khá xa.",
    186: "Hãy tập trung trước nhà ga lúc 9 giờ.",
    187: "Bữa tiệc hôm qua đã rất vui.",
    188: "Cô ấy đang mặc một chiếc váy màu đỏ.",
    189: "Tối nay tôi có việc bận nên sẽ về sớm.",
    190: "Xin hãy cho tôi biết số điện thoại của thầy/cô giáo.",
    191: "Tôi đã nhận thuốc cảm ở bệnh viện.",
    192: "Phòng của khu chung cư này rất rộng rãi.",
    193: "Tàu điện sắp đến ga và sẽ dừng lại.",
    194: "Người phụ nữ đang nói chuyện ở đằng kia là ai vậy?",
    195: "Hãy khiêng chiếc bàn sang phòng bên cạnh.",
    196: "Vào mùa hè, cứ khoảng 5 giờ sáng là trời đã sáng rồi.",
    197: "Chỉ còn 2 tuần nữa là đến kỳ thi thôi.",
    198: "Con đường này có rất nhiều xe ô tô chạy qua.",
    199: "Anh trai tôi có sức lực rất khỏe.",
    200: "Tôi đang trồng rất nhiều cà chua ngoài ban công.",
}

RUBY_TOKEN_RE = re.compile(r"\{([^{}|]+)\|([^{}|]+)\}")
KANJI_CHAR_RE = re.compile(r"[\u4e00-\u9fff々]")
HIRAGANA_READING_RE = re.compile(r"^[\u3040-\u309fー]+$")


def validate_sentence_furigana(q_num: int, sentence: str, target: str, annotated: str) -> None:
    """Strictly validates that annotated furigana matches sentence, keeps target unannotated, and covers all non-target Kanji."""
    # 1. Stripping {base|reading} -> base must reconstruct the exact plain sentence
    reconstructed = RUBY_TOKEN_RE.sub(r"\1", annotated)
    assert reconstructed == sentence, f"Q{q_num}: furigana mismatch '{reconstructed}' != '{sentence}'"

    # 2. Target word must appear verbatim (not wrapped inside ruby braces)
    assert target in annotated, f"Q{q_num}: target '{target}' must remain plain in '{annotated}'"
    idx = annotated.index(target)
    before = annotated[:idx]
    after = annotated[idx + len(target):]

    # 3. Every ruby token must have pure Hiragana reading
    for match in RUBY_TOKEN_RE.finditer(annotated):
        reading = match.group(2)
        assert HIRAGANA_READING_RE.match(reading), f"Q{q_num}: non-Hiragana reading '{reading}' in '{annotated}'"

    # 4. Zero unannotated Kanji may remain outside target
    rem_before = RUBY_TOKEN_RE.sub("", before)
    rem_after = RUBY_TOKEN_RE.sub("", after)
    leftover = KANJI_CHAR_RE.findall(rem_before) + KANJI_CHAR_RE.findall(rem_after)
    assert not leftover, f"Q{q_num}: unannotated non-target Kanji {leftover} in '{annotated}'"


def parse_paragraph_runs(paragraph: ET.Element) -> list[tuple[str, bool, bool]]:
    """Extracts (text, is_underlined, is_bold) tuples from a WordprocessingML paragraph."""
    runs: list[tuple[str, bool, bool]] = []
    for elem in paragraph:
        if elem.tag.split("}")[-1] != "r":
            continue
        rpr = elem.find("w:rPr", NS)
        u_el = rpr.find("w:u", NS) if rpr is not None else None
        is_underline = (
            u_el is not None
            and u_el.attrib.get(f"{{{W_NS}}}val", "single") != "none"
        )
        b_el = rpr.find("w:b", NS) if rpr is not None else None
        is_bold = (
            b_el is not None
            and b_el.attrib.get(f"{{{W_NS}}}val", "1") not in ("0", "false")
        )

        parts: list[str] = []
        for sub in elem:
            stag = sub.tag.split("}")[-1]
            if stag == "t":
                parts.append(sub.text or "")
            elif stag == "tab":
                parts.append("\t")
            elif stag == "br":
                parts.append("\n")
        text = "".join(parts)
        if text:
            runs.append((text, is_underline, is_bold))
    return runs


def parse_docx(docx_path: Path) -> dict:
    """Parses the 200-question JLPT N4 Kanji .docx into a normalized JSON dictionary."""
    with zipfile.ZipFile(docx_path) as archive:
        xml_bytes = archive.read("word/document.xml")

    root = ET.fromstring(xml_bytes)
    body = root.find("w:body", NS)
    if body is None:
        raise ValueError("Invalid DOCX: missing w:body element.")

    children = list(body)
    title = "Tổng ôn 200 câu Kanji JLPT N4"
    subtitle = "Trọng tâm Mondai 1 & Mondai 2 — Chuỗi luyện thi cấp tốc cùng Sensei Minchan"
    study_tips_intro = ""
    study_tips_bullets: list[str] = []

    parts_meta: dict[int, dict] = {}
    raw_questions: list[dict] = []
    answer_tables: list[list[list[str]]] = []

    current_part_num = 0
    current_part_title = ""
    current_mondai_num = 0
    current_mondai_label = ""

    idx = 0
    while idx < len(children):
        child = children[idx]
        tag = child.tag.split("}")[-1]

        if tag == "p":
            runs = parse_paragraph_runs(child)
            full_text = "".join(t for t, _, _ in runs).strip()
            if not full_text:
                idx += 1
                continue

            if idx == 0:
                title = full_text
            elif idx == 1:
                subtitle = full_text
            elif full_text.startswith("Cấu trúc phần thi Kanji"):
                lines = [ln.strip() for ln in full_text.splitlines() if ln.strip()]
                intro_lines = []
                for ln in lines:
                    if ln.startswith("•"):
                        study_tips_bullets.append(ln.lstrip("•").strip())
                    elif not ln.startswith("Cấu trúc phần thi Kanji"):
                        intro_lines.append(ln)
                study_tips_intro = " ".join(intro_lines).strip()
            elif m_part := re.match(r"^II\.(\d+)\.\s*(.+)$", full_text):
                current_part_num = int(m_part.group(1))
                # Normalize readable part title
                range_match = re.search(r"\(CÂU\s*(\d+)\s*-\s*CÂU\s*(\d+)\)", full_text, re.IGNORECASE)
                if range_match:
                    start_q, end_q = int(range_match.group(1)), int(range_match.group(2))
                    current_part_title = f"Phần {current_part_num} (Câu {start_q:02d}–{end_q:02d})"
                else:
                    current_part_title = m_part.group(2).strip()
                parts_meta[current_part_num] = {
                    "part": current_part_num,
                    "title": current_part_title,
                    "raw_heading": full_text,
                }
            elif m_mondai := re.match(r"^Mondai\s+(\d+)\s*:\s*(.+)$", full_text):
                current_mondai_num = int(m_mondai.group(1))
                current_mondai_label = (
                    "Mondai 1: Cách đọc Kanji"
                    if current_mondai_num == 1
                    else "Mondai 2: Chọn chữ Hán"
                )
            elif m_q := re.match(r"^Câu\s+(\d+)\s*:\s*", full_text):
                q_num = int(m_q.group(1))
                prefix_len = len(m_q.group(0))

                # Strip "Câu N: " prefix while preserving underline run flags
                rem = prefix_len
                segments: list[tuple[bool, str]] = []
                for text, is_u, _ in runs:
                    if rem > 0:
                        if len(text) <= rem:
                            rem -= len(text)
                            continue
                        text = text[rem:]
                        rem = 0
                    if not text:
                        continue
                    if segments and segments[-1][0] == is_u:
                        segments[-1] = (is_u, segments[-1][1] + text)
                    else:
                        segments.append((is_u, text))

                sentence = "".join(t for _, t in segments).strip()
                underlined = [t.strip() for is_u, t in segments if is_u and t.strip()]

                # Read the following non-empty paragraph containing options 1..4
                next_idx = idx + 1
                raw_opt_line = ""
                while next_idx < len(children):
                    if children[next_idx].tag.split("}")[-1] == "p":
                        nt = "".join(t for t, _, _ in parse_paragraph_runs(children[next_idx])).strip()
                        if nt:
                            raw_opt_line = nt
                            idx = next_idx
                            break
                    next_idx += 1

                parsed_opts = re.findall(r"([1-4])\.\s*([^\d]+?)(?=\s+[1-4]\.|$)", raw_opt_line)
                opt_map = {int(k): v.strip() for k, v in parsed_opts}
                if len(opt_map) != 4:
                    raise ValueError(f"Question {q_num}: expected 4 options, parsed {opt_map} from '{raw_opt_line}'")

                raw_questions.append({
                    "number": q_num,
                    "part": current_part_num,
                    "part_title": current_part_title,
                    "mondai": current_mondai_num,
                    "mondai_label": current_mondai_label,
                    "sentence": sentence,
                    "underlined": underlined,
                    "options": [opt_map[1], opt_map[2], opt_map[3], opt_map[4]],
                })

        elif tag == "tbl":
            rows_data: list[list[str]] = []
            for tr in child.findall(".//w:tr", NS):
                cells = [
                    "".join(t.text or "" for t in tc.findall(".//w:t", NS)).strip()
                    for tc in tr.findall("./w:tc", NS)
                ]
                rows_data.append(cells)
            answer_tables.append(rows_data)

        idx += 1

    # Parse answer tables
    answers_by_num: dict[int, dict] = {}
    for tbl in answer_tables:
        for row in tbl[1:]:
            if len(row) < 6 or not row[0].isdigit():
                continue
            q_num = int(row[0])
            tip_match = re.match(r"^Đ/án:\s*(\d)\s*\|\s*(.*)$", row[5])
            if not tip_match:
                raise ValueError(f"Question {q_num}: invalid answer tip format '{row[5]}'")
            answers_by_num[q_num] = {
                "kanji": row[1].strip(),
                "reading": row[2].strip(),
                "han_viet": row[3].strip(),
                "meaning_vi": row[4].strip(),
                "correct_option": int(tip_match.group(1)),
                "explanation": tip_match.group(2).strip(),
            }

    if len(raw_questions) != 200 or len(answers_by_num) != 200:
        raise ValueError(
            f"Expected 200 questions and 200 answers, got {len(raw_questions)} questions and {len(answers_by_num)} answers."
        )

    # Merge, apply audited errata fixes, and validate every single item
    final_questions: list[dict] = []
    for q in sorted(raw_questions, key=lambda x: x["number"]):
        q_num = q["number"]
        ans = answers_by_num[q_num]
        sentence = q["sentence"]
        options = list(q["options"])
        correct_option = CORRECT_OPTION_FIXES.get(q_num, ans["correct_option"])

        # Apply duplicate distractor fixes if applicable
        if q_num in OPTION_ERRATA_FIXES:
            for opt_num, replacement in OPTION_ERRATA_FIXES[q_num].items():
                options[opt_num - 1] = replacement

        # Resolve underlined target text (handling Q56 【ちょっと待って】 cleanly)
        if len(q["underlined"]) == 1:
            target = q["underlined"][0]
        else:
            sentence = sentence.replace("【", "").replace("】", "")
            expected_target = ans["kanji"] if q["mondai"] == 1 else ans["reading"]
            if expected_target not in sentence:
                raise ValueError(f"Q{q_num}: could not locate target '{expected_target}' in '{sentence}'")
            target = expected_target

        # Strict integrity checks
        assert target in sentence, f"Q{q_num}: target '{target}' not found in '{sentence}'"
        assert len(options) == 4 and len(set(options)) == 4, f"Q{q_num}: duplicate or missing options {options}"
        assert 1 <= correct_option <= 4, f"Q{q_num}: invalid correct_option {correct_option}"

        chosen_text = options[correct_option - 1]
        if q["mondai"] == 1:
            assert target == ans["kanji"], f"Q{q_num} M1 target mismatch: {target} != {ans['kanji']}"
            assert chosen_text == ans["reading"], f"Q{q_num} M1 answer mismatch: {chosen_text} != {ans['reading']}"
        elif q["mondai"] == 2:
            assert target == ans["reading"], f"Q{q_num} M2 target mismatch: {target} != {ans['reading']}"
            assert chosen_text == ans["kanji"], f"Q{q_num} M2 answer mismatch: {chosen_text} != {ans['kanji']}"
        else:
            raise ValueError(f"Q{q_num}: unexpected mondai {q['mondai']}")

        sentence_furigana = SENTENCE_FURIGANA_MAP.get(q_num, sentence)
        validate_sentence_furigana(q_num, sentence, target, sentence_furigana)

        sentence_translation_vi = SENTENCE_TRANSLATION_VI_MAP.get(q_num, "").strip()
        assert sentence_translation_vi, f"Q{q_num}: missing Vietnamese sentence translation"

        final_questions.append({
            "number": q_num,
            "part": q["part"],
            "part_title": q["part_title"],
            "mondai": q["mondai"],
            "mondai_label": q["mondai_label"],
            "sentence": sentence,
            "sentence_furigana": sentence_furigana,
            "sentence_translation_vi": sentence_translation_vi,
            "target": target,
            "options": options,
            "correct_option": correct_option,
            "kanji": ans["kanji"],
            "reading": ans["reading"],
            "han_viet": ans["han_viet"],
            "meaning_vi": ans["meaning_vi"],
            "explanation": ans["explanation"],
        })

    # Compute per-part summaries
    parts_list = []
    for p_num in sorted(parts_meta.keys()):
        p_qs = [x for x in final_questions if x["part"] == p_num]
        parts_list.append({
            "part": p_num,
            "title": parts_meta[p_num]["title"],
            "question_start": p_qs[0]["number"],
            "question_end": p_qs[-1]["number"],
            "total_questions": len(p_qs),
            "mondai_1_count": sum(1 for x in p_qs if x["mondai"] == 1),
            "mondai_2_count": sum(1 for x in p_qs if x["mondai"] == 2),
        })

    return {
        "code": "jlpt-n4-kanji-200",
        "title": "Tổng ôn 200 câu Kanji JLPT N4",
        "subtitle": subtitle,
        "level": "N4",
        "category": "Kanji",
        "source": "Sensei Minchan",
        "total_questions": len(final_questions),
        "study_tips": {
            "heading": "Hướng dẫn ôn luyện & mẹo làm bài Kanji JLPT N4",
            "intro": study_tips_intro,
            "tips": study_tips_bullets,
        },
        "parts": parts_list,
        "questions": final_questions,
    }


def main() -> None:
    repo_root = Path(__file__).resolve().parents[2]
    docx_path = repo_root / "CrawData" / "nihongo" / "tong-on-200-cau-kanji-jlpt-n4.docx"
    out_craw = repo_root / "CrawData" / "nihongo" / "jlpt_n4_kanji_200.json"
    out_seed = repo_root / "Source" / "Data" / "Seed" / "jlpt_n4_kanji_200.json"

    data = parse_docx(docx_path)
    json_text = json.dumps(data, ensure_ascii=False, indent=2) + "\n"

    out_craw.parent.mkdir(parents=True, exist_ok=True)
    out_seed.parent.mkdir(parents=True, exist_ok=True)
    out_craw.write_text(json_text, encoding="utf-8")
    out_seed.write_text(json_text, encoding="utf-8")

    m1 = sum(1 for q in data["questions"] if q["mondai"] == 1)
    m2 = sum(1 for q in data["questions"] if q["mondai"] == 2)
    print(f"SUCCESS: Converted {data['total_questions']} questions (Mondai 1: {m1}, Mondai 2: {m2})")
    print(f"  -> {out_craw}")
    print(f"  -> {out_seed}")


if __name__ == "__main__":
    main()
