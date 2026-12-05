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

# Vietnamese translations for all 4 choices of Q001..Q150 (aligned to final option order after Part 4 balancing).
OPTION_MEANINGS_VI: dict[int, list[str]] = {
    1: ["Là nơi mua sách", "Là nơi mượn sách", "Là nơi gặp bạn bè", "Là nơi trò chuyện với bạn bè"],
    2: ["Hãy kể cho mọi người", "Đừng kể cho bất kỳ ai", "Hãy hỏi mọi người", "Ai cũng muốn biết"],
    3: ["Đã đang nghỉ ngơi", "Đã đang chơi", "Đã đang hát", "Đã đang cười"],
    4: ["Đã kết hôn", "Vẫn chưa kết hôn", "Đang sống một mình", "Không làm việc"],
    5: ["Không đắng", "Không cứng", "Không bẩn", "Không lạnh"],
    6: ["Được sản xuất ở châu Âu", "Được biết đến ở châu Âu", "Được đi/lái ở châu Âu", "Được mua ở châu Âu"],
    7: ["Đẹp", "Xấu / Bẩn", "To", "Nhỏ"],
    8: ["Nóng", "Ngọt", "Lạnh (khi uống/chạm)", "Cay"],
    9: [
        "Tôi nói với Yamada: \"Hôm nay tôi không đi mua sắm được.\"",
        "Tôi nói với Yamada: \"Cùng đi mua sắm nhé?\"",
        "Tôi nói với Yamada: \"Hãy đi mua sắm đi.\"",
        "Tôi nói với Yamada: \"Từ hôm nay tôi sẽ đi mua sắm.\"",
    ],
    10: ["Cũ", "Sạch / Đẹp", "Bẩn", "Mới"],
    11: ["Có rất nhiều cơ hội", "Có rất nhiều ý tưởng", "Có rất nhiều quy tắc / luật lệ", "Có rất nhiều việc làm thêm"],
    12: [
        "Câu chuyện hôm qua là thật",
        "Câu chuyện hôm qua rất nổi tiếng",
        "Câu chuyện hôm qua không phải là thật",
        "Câu chuyện hôm qua không nổi tiếng",
    ],
    13: ["Tôi muốn có quần áo mới", "Tôi muốn có bàn và giường", "Tôi muốn có máy ảnh mới", "Tôi muốn có vở và bút"],
    14: ["Cửa hàng kia ít hàng hóa", "Cửa hàng kia ít khách", "Cửa hàng kia nhiều hàng hóa", "Cửa hàng kia đông khách"],
    15: ["Cô ấy hát dở", "Cô ấy thích hát", "Cô ấy ghét hát", "Cô ấy hát hay / giỏi"],
    16: ["Xe buýt đã dừng lại", "Xe buýt đã đến nơi", "Xe buýt đã rời bến / xuất phát", "Xe buýt đã rẽ"],
    17: ["Hãy viết to hơn nữa", "Hãy viết đơn giản hơn nữa", "Hãy viết đẹp / nắn nót hơn nữa", "Hãy viết nét đậm hơn nữa"],
    18: ["Yamada đang đợi ở đằng kia", "Yamada đang nghỉ ở đằng kia", "Yamada đang chơi ở đằng kia", "Yamada đang làm việc ở đằng kia"],
    19: ["Đẹp", "Trẻ", "Thú vị / Hài hước", "Dễ thương"],
    20: ["Không nóng", "Không mạnh", "Nóng", "Không mạnh"],
    21: ["Là việc nổi tiếng", "Là việc quan trọng", "Là việc tiện lợi", "Là việc bền chắc / khỏe mạnh"],
    22: ["Không được rẽ phải ở đây", "Không được chụp ảnh ở đây", "Không được uống đồ uống ở đây", "Không được hút thuốc ở đây"],
    23: ["Hôm qua tôi bị mẹ cười", "Hôm qua tôi được mẹ khen", "Hôm qua tôi được mẹ nhờ đi mua sắm", "Hôm qua tôi bị mẹ mắng / giận"],
    24: ["Là nơi thuê xe ô tô", "Là nơi đỗ xe ô tô", "Là nơi chế tạo / sản xuất xe ô tô", "Là nơi rửa xe ô tô"],
    25: ["Hôm qua tôi ngủ muộn", "Hôm qua tôi ngủ sớm", "Hôm qua tôi dậy muộn", "Hôm qua tôi dậy sớm"],
    26: ["Hôm qua tôi đã đi Kyoto", "Hôm kia tôi đã đi Kyoto", "Năm ngoái tôi đã đi Kyoto", "Năm kia (2 năm trước) tôi đã đi Kyoto"],
    27: ["Đã cười", "Đã gặp khó khăn / lúng túng", "Đã tức giận", "Đã ngạc nhiên / giật mình"],
    28: ["Thích chạy bộ", "Thích bơi lội", "Thích ăn uống", "Thích đọc sách"],
    29: ["Không đọc sách", "Không nghỉ ngơi", "Không làm việc nhà", "Không chơi thể thao"],
    30: ["Đã liên lạc", "Đã trả lời", "Đã nhờ vả / thỉnh cầu", "Đã giới thiệu"],
    31: ["Nơi lên máy bay cách xa đây", "Nơi lên tàu thủy cách xa đây", "Nơi mua đồ ăn cách xa đây", "Nơi mua vé cách xa đây"],
    32: ["Từ sáng trời đang mưa lạnh", "Từ sáng trời đang mưa phùn / mưa nhỏ", "Từ sáng trời đang mưa êm ả", "Từ sáng trời đang mưa to / nặng hạt"],
    33: ["Đang bán gạo cho nước khác", "Đang nhận (miễn phí) gạo từ nước khác", "Đang mua gạo từ nước khác", "Đang tặng gạo cho nước khác"],
    34: [
        "Thầy nói với Tanaka: \"Hãy chú ý nhé.\"",
        "Thầy nói với Tanaka: \"Em làm tốt lắm.\"",
        "Thầy nói với Tanaka: \"Chúng ta nghỉ một chút nhé.\"",
        "Thầy nói với Tanaka: \"Vất vả quá nhỉ.\"",
    ],
    35: ["Hãy cắt ngắn", "Hãy cắt nhỏ", "Hãy cắt mỏng", "Hãy cắt tròn"],
    36: ["Là con trai cả (thứ nhất)", "Là con gái thứ hai", "Là con gái cả (thứ nhất)", "Là con trai thứ hai"],
    37: ["Có thể làm gì?", "Cần cái gì?", "Thích cái gì?", "Ghét cái gì?"],
    38: ["Đã gặp thầy/cô", "Đã hỏi ý kiến thầy/cô", "Đã nói chuyện / trao đổi với thầy/cô", "Đã tán thành ý kiến của thầy/cô"],
    39: ["Náo nhiệt / Đông vui", "Tiện lợi", "Vắng vẻ / Buồn tẻ", "Nguy hiểm"],
    40: ["Đang bận", "Đang ngủ", "Không có ở nhà", "Đang nấu ăn"],
    41: ["Đã sửa xong / khỏi", "Đã tăng lên", "Đã bị hỏng", "Đã reo / kêu (hoặc đã trở thành)"],
    42: ["Vị không ngon", "Cơ thể không tốt", "Tai không tốt", "Tâm trạng / cảm giác không khỏe"],
    43: ["Đã mượn", "Đã mua", "Đã nhận", "Đã đưa / cho"],
    44: ["Đã trở nên nóng", "Đã trở nên nguội lạnh", "Đã trở nên ít đi", "Đã trở nên âm ấm / nguội bớt"],
    45: [
        "Bạn tôi nói với tôi: \"Xin lỗi.\"",
        "Bạn tôi nói với tôi: \"Hãy cố gắng lên nhé.\"",
        "Bạn tôi nói với tôi: \"Xin chào.\"",
        "Bạn tôi nói với tôi: \"Cảm ơn.\"",
    ],
    46: ["Đang bán trái cây sang nước ngoài", "Đang mua trái cây từ nước ngoài", "Đang hái / lấy trái cây", "Đang vứt bỏ trái cây"],
    47: ["Đi đâu đó rất vất vả / khó khăn", "Đi đâu đó rất đơn giản", "Đi đâu đó rất dễ dàng", "Đi đâu đó rất nguy hiểm"],
    48: ["Thời tiết ấm áp", "Thời tiết mát mẻ", "Thời tiết xấu", "Thời tiết đẹp"],
    49: ["Hãy lên xe", "Hãy nhận ra xe", "Hãy chú ý / cẩn thận xe cộ", "Hãy đợi xe"],
    50: [
        "Trưởng phòng nói với Ken: \"Cảm ơn cậu.\"",
        "Trưởng phòng nói với Ken: \"Hãy giữ gìn sức khỏe nhé.\"",
        "Trưởng phòng nói với Ken: \"Hãy đi thong thả nhé.\"",
        "Trưởng phòng nói với Ken: \"Hãy về sớm nhé.\"",
    ],
    51: ["Kỳ thi đã không khó", "Kỳ thi đã đơn giản", "Đã không làm được bài thi", "Đã làm bài thi rất tốt"],
    52: [
        "Hãy cho biết bao nhiêu người đã nghỉ",
        "Hãy cho biết tiền lương bị nghỉ",
        "Hãy cho biết tại sao lại nghỉ",
        "Hãy cho biết đã nghỉ khi nào",
    ],
    53: ["Anh Honda đang sống ở đây", "Anh Honda đang làm việc ở đây", "Anh Honda đã kết hôn ở đây", "Anh em của Honda là người này"],
    54: ["Đã trở nên bẩn", "Đã kiểm tra / tra cứu", "Đã dọn cho gọn gàng, sạch sẽ", "Đã xem / nhìn"],
    55: [
        "Hayashi nói với Linh: \"Chúng ta dậy sớm nhé.\"",
        "Hayashi nói với Linh: \"Hãy đến nhà tôi chơi nhé.\"",
        "Hayashi nói với Linh: \"Tôi không hiểu.\"",
        "Hayashi nói với Linh: \"Tôi xin phép.\"",
    ],
    56: ["Đang chuẩn bị", "Đang dọn dẹp", "Đang ăn", "Đang xem"],
    57: ["Đã trở nên nguy hiểm", "Đã trở nên tiện lợi", "Đã trở nên náo nhiệt", "Đã trở nên ồn ào"],
    58: ["Viết được nhiều quá nhỉ", "Viết đơn giản quá nhỉ", "Viết giỏi / hay quá nhỉ", "Viết được đại khái rồi nhỉ"],
    59: ["Đã vào trường (nhập học)", "Đã vào bệnh viện (nhập viện)", "Đã ra khỏi bệnh viện (xuất viện)", "Đã ra khỏi trường (tốt nghiệp)"],
    60: [
        "Machida nói với Ari: \"Chào buổi sáng.\"",
        "Machida nói với Ari: \"Tôi đến ngay.\"",
        "Machida nói với Ari: \"Bạn giỏi quá nhỉ.\"",
        "Machida nói với Ari: \"Tạm biệt.\"",
    ],
    61: ["Đã ra trường / tốt nghiệp", "Đã vào trường / nhập học", "Đã đến đón", "Đã nghỉ"],
    62: ["Là vợ tôi", "Là chồng tôi (cách gọi khiêm nhường)", "Là ông tôi", "Là bà tôi"],
    63: ["Có / Được tổ chức", "Kết thúc", "Đi", "Ra / Tham dự"],
    64: ["Đã quay về", "Đã tìm kiếm", "Đã nghỉ ngơi", "Đã đi ra ngoài"],
    65: [
        "Bố nói với em trai: \"Không được chơi game.\"",
        "Bố nói với em trai: \"Bố cho con quà này.\"",
        "Bố nói với em trai: \"Hãy cố gắng lên nhé.\"",
        "Bố nói với em trai: \"Hãy đến chơi nhé.\"",
    ],
    66: ["Đã xếp hàng / bày ra", "Đã gửi đi", "Đã dọn dẹp", "Đã kiểm tra / xem xét"],
    67: ["Cần (thiết)", "Không có", "Có", "Quan trọng"],
    68: ["Là âm thanh tuyệt vời", "Là âm thanh hay / trong trẻo", "Là âm thanh kỳ lạ / bất thường", "Là âm thanh tươi sáng"],
    69: ["Đã học lại thêm một lần nữa", "Đã học trước (soạn bài trước)", "Đã thông báo", "Đã bắt đầu"],
    70: [
        "Mẹ nói với con trai: \"Xin lỗi.\"",
        "Mẹ nói với con trai: \"Con có sao không?\"",
        "Mẹ nói với con trai: \"Mẹ về rồi đây.\"",
        "Mẹ nói với con trai: \"Mừng con về nhà.\"",
    ],
    71: ["Đã hỏi / nghe", "Đã chỉ / hướng dẫn", "Đã biết", "Đã nhớ"],
    72: ["Ít hành khách", "Đông hành khách", "Không có chỗ ngồi", "Có nhiều ghế ngồi"],
    73: ["Nổi tiếng", "Đẹp", "Bẩn / Xấu", "Hiếm có / Lạ"],
    74: ["Đang chạy", "Đang sửa chữa", "Đang sản xuất / chế tạo", "Đang sử dụng"],
    75: [
        "Bạn nói với tôi: \"Cùng đi xem phim nhé?\"",
        "Bạn nói với tôi: \"Tôi đến nhà bạn được không?\"",
        "Bạn nói với tôi: \"Đến chỗ này đi bằng cách nào vậy?\"",
        "Bạn nói với tôi: \"Hãy đợi tôi nhé.\"",
    ],
    76: ["Từ bệnh viện trở về nhà", "Ở lại qua đêm tại bệnh viện", "Đi ra ngoài", "Đi đến bệnh viện"],
    77: ["Đã trở nên nhẹ hơn", "Đã trở nên nặng hơn (tăng cân)", "Đã trở nên nhỏ lại", "Đã trở nên thon gầy hơn"],
    78: ["Không bị sai / Chính xác", "Không đúng", "Không thay đổi", "Không mua"],
    79: ["Sau khi ăn cơm", "Trước khi ăn cơm", "Sau khi nấu ăn", "Sau khi đi mua sắm"],
    80: [
        "Murasaki nói: \"Hãy đến nhé.\"",
        "Murasaki nói: \"Tôi sẽ đi.\"",
        "Murasaki nói: \"Đây là anh Miguel.\"",
        "Murasaki nói: \"Hãy đợi ở đây nhé.\"",
    ],
    81: ["Đã ở lại một đêm", "Đang sống luôn ở đó", "Đã không đi chơi", "Đã về sớm"],
    82: ["Đã trở nên sáng", "Đã trở nên sạch / đẹp", "Đã trở nên tối", "Đã trở nên ngắn lại"],
    83: ["Đã không bắt đầu", "Đã bị trễ / muộn", "Đã tiếp tục", "Đã dừng / nghỉ"],
    84: ["Kế hoạch", "Đặt trước", "Chuẩn bị sẵn sàng", "Chăm sóc / Giúp đỡ"],
    85: ["Bị mắng / rầy la", "Được khen", "Được mời / rủ", "Được nhờ vả"],
    86: ["Là nơi mua sách", "Là nơi mượn sách", "Là nơi gặp bạn bè", "Là nơi trò chuyện với bạn bè"],
    87: ["Là nơi xem tranh", "Là nơi tập thể dục", "Là nơi hút thuốc", "Là nơi uống cà phê và các đồ uống khác"],
    88: ["Là nơi đến khi bị bệnh", "Là nơi cắt tóc", "Là nơi xem tranh", "Là nơi bán thuốc"],
    89: ["Là nơi lên tàu thủy", "Là nơi lên máy bay", "Là nơi đỗ xe ô tô", "Là nơi lên tàu điện"],
    90: ["Là nơi lên tàu điện", "Là nơi lên xe buýt", "Là nơi lên taxi", "Là nơi lên máy bay"],
    91: [
        "Đến nhà anh trai của bố (bác trai)",
        "Đến nhà chị gái của bố (bác gái / cô)",
        "Đến nhà anh trai của mẹ (bác trai / cậu)",
        "Đến nhà em trai của mẹ (cậu)",
    ],
    92: ["Có biết không?", "Đã nghe / hỏi chưa?", "Đã đi chưa?", "Đã gặp chưa?"],
    93: ["Đã trao đổi / bàn bạc", "Đã gặp mặt", "Đã được khen", "Đã bị mắng"],
    94: [
        "Smith đang học tiếng Anh từ Tanaka",
        "Smith đang nhận tiếng Anh từ Tanaka",
        "Tanaka đang học tiếng Anh từ Smith",
        "Tanaka đang dạy tiếng Anh cho Smith",
    ],
    95: ["Đã nói \"Xin lỗi\"", "Đã nói \"Cảm ơn\"", "Đã nói \"Chúc mừng\"", "Đã nói \"Tạm biệt\""],
    96: ["Đã nói \"Xin lỗi / Làm phiền\"", "Đã nói \"Chúc mừng\"", "Đã nói \"Chào buổi sáng\"", "Đã nói \"Xin mời\""],
    97: ["Đã nói lời cảm ơn", "Đã nói lời chúc mừng", "Đã nói lời thăm hỏi (người bệnh)", "Đã xin lỗi"],
    98: ["Hãy xin lỗi", "Hãy chào hỏi", "Hãy nói lời cảm ơn", "Hãy chú ý / cẩn thận"],
    99: ["Đã gặp mỗi ngày", "Đã gặp hôm kia", "Đã một thời gian không gặp", "Đã gặp lần đầu tiên"],
    100: ["Đã phàn nàn", "Đã nói lời cảm ơn", "Đã xin lỗi", "Đã khen ngợi"],
    101: [
        "Đã nói \"Tôi đi đây\"",
        "Đã nói \"Xin phép ăn cơm\"",
        "Đã nói \"Tôi đã về\"",
        "Đã nói \"Tôi xin phép về trước\"",
    ],
    102: ["Đã không đi", "Đã thi đỗ", "Đã thi trượt (không đạt)", "Đã đạt điểm cao"],
    103: ["Là bác sĩ", "Là sinh viên", "Là nhân viên cửa hàng", "Là nhân viên thư viện"],
    104: ["Đã học lại điều vừa học thêm một lần nữa", "Đã học bài tiếp theo (soạn bài trước)", "Đã tự học một mình", "Đã làm bài tập về nhà"],
    105: ["Đã vào đại học", "Đã bỏ học đại học", "Đã nghỉ học đại học", "Đã ra trường (tốt nghiệp đại học)"],
    106: ["Nguy hiểm", "Nguy hiểm / Không an toàn", "Không nguy hiểm", "Không bền chắc / Không khỏe"],
    107: ["Có rất nhiều", "Có đầy đủ", "Không có nhiều (thiếu / ít)", "Hoàn toàn không có"],
    108: ["Đã rửa mặt", "Đã tắm rửa cơ thể", "Đã rửa xe", "Đã giặt quần áo"],
    109: ["Đã trở nên ấm áp", "Đã trở nên mát mẻ", "Đã trở nên lạnh", "Đã trở nên xấu đi"],
    110: ["Đã giật mình / ngạc nhiên", "Đã vui mừng", "Đã buồn bã", "Đã khóc"],
    111: ["Cái mũ kia đã từng to", "To hơn cái mũ kia", "Nghe nói cái mũ kia to", "Có lẽ cái mũ kia to"],
    112: ["Đã tăng lên một chút", "Đã tăng lên khá nhiều", "Đã giảm đi một chút", "Đã giảm đi khá nhiều"],
    113: ["Hãy đến sớm hết mức có thể", "Nhất định phải đến sớm", "Nhất định (rất mong) hãy đến sớm", "Hãy đến thong thả"],
    114: ["Đã đọc nhiều lần nhưng vẫn không hiểu", "Nếu đọc nhiều lần thì sẽ hiểu", "Nếu không đọc thì không hiểu", "Dù đọc vẫn hiểu"],
    115: ["Chỉ có 1 người", "Có một ít", "Hoàn toàn không có ai", "Không có nhiều lắm"],
    116: ["Trưa hôm qua anh Yamada đã đến", "Tối hôm qua anh Yamada đã đến", "Tối hôm kia anh Yamada đã đến", "Tối nay anh Yamada đã đến"],
    117: ["Đã ăn xong từ rất lâu rồi", "Vừa mới ăn xong tức thì", "Sắp ăn xong rồi", "Vẫn chưa ăn xong"],
    118: ["Đã không suôn sẻ / không thành công", "Đã suôn sẻ / thành công", "Đã bắt đầu", "Đã kết thúc"],
    119: ["Hãy dọn cho gọn gàng, sạch sẽ", "Hãy lau chùi", "Hãy trang trí", "Hãy đặt / để lên"],
    120: ["Đi ngay lập tức", "Mãi không đến", "Có rất nhiều người đang đi trên xe", "Không có nhiều người đi trên xe (vắng khách)"],
    121: ["Tôi đã giúp bạn chuyển nhà", "Tôi đã được bạn giúp chuyển nhà", "Tôi đã không giúp bạn", "Đã không chuyển nhà"],
    122: ["Đang làm việc ở bệnh viện", "Đang nằm viện (nhập viện)", "Đã xuất viện", "Đã đi thăm bệnh"],
    123: ["Có thứ gì đó để ăn", "Có một ít đồ để ăn", "Hầu như không có gì để ăn", "Hoàn toàn không có gì để ăn"],
    124: ["Đã được mời / gọi", "Đã kết thúc", "Đã đi", "Đã tổ chức / tiến hành"],
    125: ["Tàu điện đã bị trễ", "Tàu điện đã rất đông", "Đã làm mất vé", "Vì trễ giờ nên không lên được tàu điện"],
    126: ["Đã đến nơi", "Đã về", "Đã được giao tới", "Đã rời bến / xuất phát"],
    127: ["Ông và bà sẽ sang Nhật", "Anh trai và chị gái sẽ sang Nhật", "Bố và mẹ sẽ sang Nhật", "Em trai và em gái sẽ sang Nhật"],
    128: ["Sáng hôm qua có động đất", "Sáng hôm nay có động đất", "Trưa hôm qua có động đất", "Trưa hôm nay có động đất"],
    129: ["Hoàn toàn không nói", "Chỉ thỉnh thoảng mới nói", "Không muốn nói", "Không thể nói"],
    130: ["Nhất định sẽ về nước", "Dự định sẽ về nước", "Có lẽ sẽ không về nước", "Không muốn về nước"],
    131: [
        "Chưa từng làm việc ở công ty Nhật",
        "Không muốn làm việc ở công ty Nhật",
        "Dự định làm việc ở công ty Nhật",
        "Đã từng làm việc ở công ty Nhật",
    ],
    132: ["Đã trở nên nhiều hơn", "Đã trở nên ít hơn", "Quá nhiều", "Quá ít"],
    133: ["Đã trở nên lo lắng", "Đã hết lo lắng", "Đã không biết phải làm thế nào", "Đã gặp khó khăn / bối rối"],
    134: ["Đã nói", "Đã dạy / chỉ bảo", "Đã bàn bạc / thảo luận cùng nhau", "Đã giải thích"],
    135: ["Đã đi mất rồi", "Sẽ không đến", "Muốn xe đến", "Chắc sắp đến rồi"],
    136: ["Có đầy đủ", "Không đủ (chắc chắn thiếu)", "Không đủ cũng không sao", "Có lẽ sẽ không đủ"],
    137: ["Trông có vẻ rảnh rỗi", "Không bận", "Anh ấy đã nói là đang bận", "Trông có vẻ tiện lợi"],
    138: ["Đang định làm giúp anh ấy", "Đang định nhờ anh ấy", "Đang nghĩ là phải làm", "Đang nghĩ là làm cũng được"],
    139: ["Đến thăm (khiêm nhường ngữ)", "Nghe / Hỏi", "Nói chuyện", "Gọi / Mời"],
    140: [
        "Thầy nói với tôi: \"Em làm tốt lắm.\"",
        "Thầy nói với tôi: \"Hãy chú ý nhé.\"",
        "Thầy nói với tôi: \"Hãy dậy sớm đi.\"",
        "Thầy nói với tôi: \"Hãy giữ trật tự.\"",
    ],
    141: ["Đã nhớ / học thuộc", "Đã đọc", "Đã tra (từ điển)", "Đã quên"],
    142: ["Không tối", "Không chật / hẹp", "Không bẩn", "Không lạnh"],
    143: ["Đã mang đi", "Đã nhặt lên", "Đã nhờ vả", "Đã vứt bỏ"],
    144: ["Đã đến sớm hơn giờ quy định", "Đã không đến đúng giờ", "Đã không dừng lại", "Đã không di chuyển / hoạt động"],
    145: ["Có thời gian (rảnh / thuận tiện)", "Bận rộn", "Không có tiền", "Sức khỏe không tốt"],
    146: ["Không cay", "Không ngon", "Không ngọt", "Không đắng"],
    147: ["Không được lái xe", "Không được rửa xe", "Không được đỗ xe", "Không được sửa xe"],
    148: ["Đã dạy / chỉ bảo", "Đã nói", "Đã trò chuyện", "Đã hỏi"],
    149: ["Là người nghiêm khắc", "Là người nghiêm túc / chăm chỉ", "Là người tốt bụng / hiền hậu", "Là người sôi nổi / vui vẻ"],
    150: ["Đã quên", "Đã bắt đầu", "Đã tiếp tục", "Đã làm xong / hoàn thành"],
}

# Complete {Kanji|hiragana} furigana for all 150 Mondai 4 prompt sentences.
# Note: On Q008 ("冷たい" -> "つめたいです"), target Kanji stays plain so Furigana mode does not spoil the reading test.
SENTENCE_FURIGANA: dict[int, str] = {
    1: "ここは{図書館|としょかん}です。",
    2: "その{話|はなし}は{秘密|ひみつ}です。",
    3: "{田中|たなか}さんはにこにこしていました。",
    4: "{山田|やまだ}さんは{独身|どくしん}です。",
    5: "このパンはやわらかいです。",
    6: "この{車|くるま}はヨーロッパの{車|くるま}です。",
    7: "{田中|たなか}さんの{字|じ}は{細|こま}かいです。",
    8: "このお{茶|ちゃ}は冷たいです。",
    9: "{私|わたし}は{山田|やまだ}さんを{買|か}い{物|もの}に{誘|さそ}いました。",
    10: "この{机|つくえ}はよごれています。",
    11: "ここには{規則|きそく}がたくさんあります。",
    12: "きのうの{話|はなし}はうそでした。",
    13: "{新|あたら}しい{家具|かぐ}がほしいです。",
    14: "あの{店|みせ}はすいています。",
    15: "{彼女|かのじょ}は{歌|うた}がうまいです。",
    16: "バスが{出発|しゅっぱつ}しました。",
    17: "もっとていねいに{書|か}いてください。",
    18: "{山田|やまだ}さんはあそこでアルバイトをしています。",
    19: "あの{人|ひと}は{美|うつく}しいです。",
    20: "このスープはぬるいです。",
    21: "これはとても{大事|だいじ}なことです。",
    22: "ここは{禁煙|きんえん}です。",
    23: "きのう、{母|はは}にしかられました。",
    24: "ここは{車|くるま}を{生産|せいさん}するところです。",
    25: "きのう、{寝坊|ねぼう}しました。",
    26: "２{年前|ねんまえ}に{京都|きょうと}へ{行|い}きました。",
    27: "その{話|はなし}を{聞|き}いて、びっくりしました。",
    28: "{私|わたし}は{水泳|すいえい}が{好|す}きです。",
    29: "{最近|さいきん}{忙|いそが}しくて、{運動|うんどう}していません。",
    30: "{私|わたし}は{森|もり}さんに{頼|たの}みました。",
    31: "{空港|くうこう}はここから{遠|とお}いです。",
    32: "{朝|あさ}から{雨|あめ}がざあざあ{降|ふ}っています。",
    33: "この{国|くに}は{米|こめ}を{輸入|ゆにゅう}しています。",
    34: "{田中|たなか}さんは{先生|せんせい}にほめられました。",
    35: "にんじんを{細|こま}かく{切|き}ってください。",
    36: "あそこにいる{人|ひと}は{私|わたし}の{長女|ちょうじょ}です。",
    37: "{森|もり}さんは{何|なに}が{必要|ひつよう}ですか。",
    38: "{私|わたし}は{先生|せんせい}に{相談|そうだん}しました。",
    39: "この{道|みち}は{夜|よる}、{危険|きけん}です。",
    40: "{妻|つま}は{留守|るす}です。",
    41: "ファクスが{故障|こしょう}しました。",
    42: "{気分|きぶん}がよくないです。",
    43: "{田中|たなか}さんにノートを{渡|わた}しました。",
    44: "お{茶|ちゃ}が{冷|ひ}えました。",
    45: "{私|わたし}は{友達|ともだち}にあやまられました。",
    46: "{果物|くだもの}を{輸出|ゆしゅつ}しています。",
    47: "{交通|こうつう}が{不便|ふべん}になりました。",
    48: "きのうはひどい{天気|てんき}でした。",
    49: "{狭|せま}い{道|みち}では{車|くるま}に{気|き}をつけてください。",
    50: "{健|けん}さんは{部長|ぶちょう}にお{礼|れい}を{言|い}われました。",
    51: "{試験|しけん}に{失敗|しっぱい}しました。",
    52: "{会社|かいしゃ}を{休|やす}んだ{理由|りゆう}を{教|おし}えてください。",
    53: "{本田|ほんだ}さんの{家|いえ}はここです。",
    54: "{机|つくえ}の{中|なか}をかたづけました。",
    55: "リンさんは{林|はやし}さんに{招待|しょうたい}されました。",
    56: "パーティーの{用意|ようい}をしています。",
    57: "{車|くるま}が{増|ふ}えて、この{道|みち}は{危険|きけん}になりました。",
    58: "すばらしい{作文|さくぶん}ですね。",
    59: "ジャンさんは{４月|しがつ}に{入院|にゅういん}しました。",
    60: "アリさんは{町田|まちだ}さんにあいさつされました。",
    61: "{弟|おとうと}は{大学|だいがく}に{入学|にゅうがく}しました。",
    62: "あそこにいる{人|ひと}は{私|わたし}の{夫|おっと}です。",
    63: "あした、{卒業式|そつぎょうしき}が{行|おこな}われます。",
    64: "{会社|かいしゃ}にもどりました。",
    65: "{弟|おとうと}は{父|ちち}に{注意|ちゅうい}されました。",
    66: "{荷物|にもつ}をチェックしました。",
    67: "パスポートが{必要|ひつよう}です。",
    68: "{変|へん}な{音|おと}がしました。",
    69: "{難|むずか}しいところを{復習|ふくしゅう}しました。",
    70: "{息子|むすこ}は{母|はは}を{心配|しんぱい}させました。",
    71: "{道|みち}を{案内|あんない}しました。",
    72: "{港|みなと}へ{行|い}くバスはすいています。",
    73: "この{公園|こうえん}の{花|はな}は{見事|みごと}です。",
    74: "この{工場|こうじょう}で{自転車|じてんしゃ}を{生産|せいさん}しています。",
    75: "{私|わたし}は{友達|ともだち}に{道|みち}をたずねられました。",
    76: "{田中|たなか}さんはあした{退院|たいいん}します。",
    77: "{最近|さいきん}、{妹|いもうと}は{太|ふと}りました。",
    78: "その{答|こた}えは{確|たし}かです。",
    79: "{食事|しょくじ}の{後|あと}で{散歩|さんぽ}します。",
    80: "{私|わたし}は{村崎|むらさき}さんに{紹介|しょうかい}されました。",
    81: "{田中|たなか}さんの{家|いえ}に{泊|と}まりました。",
    82: "{電気|でんき}をつけました。",
    83: "{授業|じゅぎょう}に{間|ま}に{合|あ}いませんでした。",
    84: "{旅行|りょこう}の{準備|じゅんび}をしています。",
    85: "{弟|おとうと}はおこられました。",
    86: "ここは{図書館|としょかん}です。",
    87: "ここは{喫茶店|きっさてん}です。",
    88: "ここは{病院|びょういん}です。",
    89: "ここは{駐車場|ちゅうしゃじょう}です。",
    90: "ここは{空港|くうこう}です。",
    91: "{叔母|おば}の{家|いえ}へ{行|い}きます。",
    92: "{先生|せんせい}のお{宅|たく}をご{存|ぞん}じですか。",
    93: "きのう、{社長|しゃちょう}にお{目|め}にかかりました。",
    94: "スミスさんは{田中|たなか}さんに{英語|えいご}を{教|おし}えています。",
    95: "あやまりました。",
    96: "あいさつしました。",
    97: "「おめでとう」と{言|い}いました。",
    98: "{気|き}をつけてください。",
    99: "{田中|たなか}さんに{久|ひさ}しぶりに{会|あ}いました。",
    100: "「いい{時計|とけい}ですね」と{言|い}いました。",
    101: "{仕事|しごと}が{終|お}わって、{会社|かいしゃ}を{出|で}ます。",
    102: "{試験|しけん}に{落|お}ちました。",
    103: "{山田|やまだ}さんは{大学|だいがく}に{通|かよ}っています。",
    104: "うちで{復習|ふくしゅう}しました。",
    105: "{去年|きょねん}、{大学|だいがく}を{卒業|そつぎょう}しました。",
    106: "ここは{安全|あんぜん}です。",
    107: "{水|みず}が{足|た}りません。",
    108: "{洗濯|せんたく}しました。",
    109: "{冷|ひ}えました。",
    110: "{知|し}らせを{聞|き}いて、おどろきました。",
    111: "あの{帽子|ぼうし}は{大|おお}きそうです。",
    112: "ゴルフをする{人|ひと}がずいぶん{増|ふ}えました。",
    113: "できるだけ{早|はや}く{来|き}てください。",
    114: "{何度|なんど}{読|よ}んでも{分|わ}かりません。",
    115: "{友達|ともだち}が{一人|ひとり}もいません。",
    116: "ゆうべ、{山田|やまだ}さんが{来|き}ました。",
    117: "ちょうど{今|いま}、{食|た}べ{終|お}わりました。",
    118: "{計画|けいかく}は{失敗|しっぱい}しました。",
    119: "{机|つくえ}の{上|うえ}をかたづけなさい。",
    120: "{駅|えき}へ{行|い}くバスはすいています。",
    121: "{友達|ともだち}に「{引越|ひっこ}しを{手伝|てつだ}ってください」と{頼|たの}まれました。",
    122: "{私|わたし}は{病院|びょういん}に{勤|つと}めています。",
    123: "{何|なに}も{食|た}べるものがありません。",
    124: "パーティーを{開|ひら}きました。",
    125: "{電車|でんしゃ}に{間|ま}に{合|あ}いませんでした。",
    126: "バスが{出発|しゅっぱつ}しました。",
    127: "{来月|らいげつ}、{両親|りょうしん}が{日本|にほん}へ{来|き}ます。",
    128: "けさ、{地震|じしん}がありました。",
    129: "{日本語|にほんご}を{話|はな}す{機会|きかい}があまりありません。",
    130: "{私|わたし}は{来年|らいねん}{帰国|きこく}するつもりです。",
    131: "{私|わたし}は{日本|にほん}の{会社|かいしゃ}で{働|はたら}いた{経験|けいけん}がありません。",
    132: "{日本語|にほんご}を{勉強|べんきょう}する{人|ひと}が{増|ふ}えました。",
    133: "{手紙|てがみ}を{読|よ}んで、{安心|あんしん}しました。",
    134: "{学校|がっこう}のことを{先生|せんせい}に{相談|そうだん}しました。",
    135: "バスはもうすぐ{来|く}るはずです。",
    136: "{時間|じかん}が{足|た}りないかもしれません。",
    137: "{彼|かれ}は{都合|つごう}が{悪|わる}そうです。",
    138: "この{仕事|しごと}は{彼|かれ}に{頼|たの}もうと{思|おも}っています。",
    139: "あした、{先生|せんせい}のお{宅|たく}にお{邪魔|じゃま}します。",
    140: "{私|わたし}は{先生|せんせい}にほめられました。",
    141: "{辞書|じしょ}で{言葉|ことば}の{意味|いみ}を{調|しら}べました。",
    142: "この{部屋|へや}は{広|ひろ}いです。",
    143: "{荷物|にもつ}をあちらへ{運|はこ}びました。",
    144: "{電車|でんしゃ}が{遅|おく}れました。",
    145: "きょうは{都合|つごう}がいいです。",
    146: "この{料理|りょうり}はまずいです。",
    147: "ここに{車|くるま}を{止|と}めてはいけません。",
    148: "{先生|せんせい}に{質問|しつもん}しました。",
    149: "{彼|かれ}は{親切|しんせつ}な{人|ひと}です。",
    150: "{宿題|しゅくだい}が{終|お}わりました。",
}

# Natural Vietnamese translations of the Japanese prompt sentences for Q001..Q150.
SENTENCE_TRANSLATIONS_VI: dict[int, str] = {
    1: "Đây là thư viện.",
    2: "Câu chuyện đó là bí mật.",
    3: "Anh Tanaka đã đang mỉm cười tươi.",
    4: "Anh Yamada vẫn còn độc thân.",
    5: "Chiếc bánh mì này mềm.",
    6: "Chiếc xe ô tô này là xe của châu Âu.",
    7: "Chữ viết của anh Tanaka rất nhỏ (nét mảnh).",
    8: "Trà này lạnh.",
    9: "Tôi đã rủ anh Yamada đi mua sắm.",
    10: "Cái bàn này đang bị bẩn.",
    11: "Ở đây có rất nhiều quy định / nội quy.",
    12: "Câu chuyện hôm qua là nói dối.",
    13: "Tôi muốn có đồ nội thất mới.",
    14: "Cửa hàng kia đang vắng khách.",
    15: "Cô ấy hát rất hay.",
    16: "Xe buýt đã xuất phát.",
    17: "Xin hãy viết cẩn thận / nắn nót hơn nữa.",
    18: "Anh Yamada đang làm thêm ở đằng kia.",
    19: "Người kia thật đẹp.",
    20: "Món súp này bị nguội / âm ấm.",
    21: "Đây là một việc rất quan trọng.",
    22: "Ở đây cấm hút thuốc.",
    23: "Hôm qua tôi đã bị mẹ mắng.",
    24: "Đây là nơi sản xuất xe ô tô.",
    25: "Hôm qua tôi đã ngủ quên (dậy muộn).",
    26: "Tôi đã đi Kyoto vào 2 năm trước.",
    27: "Nghe câu chuyện đó xong, tôi đã rất giật mình / ngạc nhiên.",
    28: "Tôi thích môn bơi lội.",
    29: "Gần đây bận quá nên tôi không tập thể dục.",
    30: "Tôi đã nhờ anh Mori.",
    31: "Sân bay cách xa nơi này.",
    32: "Từ sáng trời đã mưa xối xả.",
    33: "Đất nước này đang nhập khẩu gạo.",
    34: "Anh Tanaka đã được thầy giáo khen.",
    35: "Hãy thái nhỏ củ cà rốt.",
    36: "Người đang ở đằng kia là con gái cả của tôi.",
    37: "Anh Mori cần những gì?",
    38: "Tôi đã trao đổi / bàn bạc với thầy giáo.",
    39: "Con đường này vào ban đêm rất nguy hiểm.",
    40: "Vợ tôi đang vắng nhà.",
    41: "Máy fax đã bị hỏng.",
    42: "Tôi cảm thấy trong người không khỏe / khó chịu.",
    43: "Tôi đã đưa cuốn vở cho anh Tanaka.",
    44: "Trà đã nguội lạnh rồi.",
    45: "Tôi đã được bạn xin lỗi.",
    46: "Đang xuất khẩu trái cây.",
    47: "Giao thông đã trở nên bất tiện.",
    48: "Hôm qua thời tiết thật tồi tệ.",
    49: "Ở đường hẹp xin hãy cẩn thận xe cộ.",
    50: "Anh Ken đã được trưởng phòng nói lời cảm ơn.",
    51: "Tôi đã trượt kỳ thi (thi không đạt).",
    52: "Hãy cho tôi biết lý do bạn nghỉ làm.",
    53: "Nhà của anh Honda ở đây.",
    54: "Tôi đã dọn dẹp bên trong bàn học.",
    55: "Chị Linh đã được anh Hayashi mời.",
    56: "Tôi đang chuẩn bị cho bữa tiệc.",
    57: "Xe cộ tăng lên nên con đường này đã trở nên nguy hiểm.",
    58: "Bài văn thật tuyệt vời nhỉ.",
    59: "Anh Jean đã nhập viện vào tháng 4.",
    60: "Anh Ari đã được anh Machida chào hỏi.",
    61: "Em trai tôi đã nhập học đại học.",
    62: "Người đang ở đằng kia là chồng tôi.",
    63: "Ngày mai lễ tốt nghiệp sẽ được tổ chức.",
    64: "Tôi đã quay trở lại công ty.",
    65: "Em trai tôi đã bị bố nhắc nhở / cảnh cáo.",
    66: "Tôi đã kiểm tra hành lý.",
    67: "Cần phải có hộ chiếu.",
    68: "Đã phát ra âm thanh kỳ lạ.",
    69: "Tôi đã ôn tập lại những phần khó.",
    70: "Con trai đã làm mẹ lo lắng.",
    71: "Tôi đã chỉ đường / dẫn đường.",
    72: "Xe buýt đi ra cảng đang vắng khách.",
    73: "Hoa ở công viên này thật tuyệt đẹp.",
    74: "Ở nhà máy này đang sản xuất xe đạp.",
    75: "Tôi đã được bạn hỏi đường.",
    76: "Anh Tanaka ngày mai sẽ xuất viện.",
    77: "Gần đây em gái tôi đã tăng cân / béo lên.",
    78: "Câu trả lời đó là chính xác / chắc chắn.",
    79: "Tôi sẽ đi dạo sau bữa ăn.",
    80: "Tôi đã được anh Murasaki giới thiệu.",
    81: "Tôi đã ngủ lại qua đêm ở nhà anh Tanaka.",
    82: "Tôi đã bật đèn lên.",
    83: "Tôi đã không kịp giờ học.",
    84: "Tôi đang chuẩn bị cho chuyến du lịch.",
    85: "Em trai tôi đã bị mắng.",
    86: "Đây là thư viện.",
    87: "Đây là quán cà phê.",
    88: "Đây là bệnh viện.",
    89: "Đây là bãi đỗ xe.",
    90: "Đây là sân bay.",
    91: "Tôi đi đến nhà cô / dì / bác gái.",
    92: "Bạn có biết nhà của thầy giáo không?",
    93: "Hôm qua tôi đã gặp giám đốc (kính ngữ).",
    94: "Anh Smith đang dạy tiếng Anh cho anh Tanaka.",
    95: "Tôi đã xin lỗi.",
    96: "Tôi đã chào hỏi.",
    97: "Tôi đã nói \"Chúc mừng\".",
    98: "Xin hãy cẩn thận / chú ý.",
    99: "Lâu lắm rồi tôi mới gặp lại anh Tanaka.",
    100: "Tôi đã nói \"Chiếc đồng hồ đẹp quá nhỉ\".",
    101: "Làm xong việc rồi tôi rời khỏi công ty.",
    102: "Tôi đã thi trượt.",
    103: "Anh Yamada đang đi học đại học.",
    104: "Tôi đã ôn bài ở nhà.",
    105: "Năm ngoái tôi đã tốt nghiệp đại học.",
    106: "Ở đây rất an toàn.",
    107: "Nước không đủ (bị thiếu nước).",
    108: "Tôi đã giặt quần áo.",
    109: "Trời (hoặc đồ ăn/nước) đã trở lạnh.",
    110: "Nghe tin báo xong tôi đã rất bất ngờ.",
    111: "Chiếc mũ kia trông có vẻ to.",
    112: "Số người chơi golf đã tăng lên rất nhiều.",
    113: "Xin hãy đến sớm nhất có thể.",
    114: "Dù đọc bao nhiêu lần tôi vẫn không hiểu.",
    115: "Tôi không có lấy một người bạn nào.",
    116: "Tối hôm qua anh Yamada đã đến.",
    117: "Tôi vừa mới ăn xong ngay lúc này.",
    118: "Kế hoạch đã thất bại.",
    119: "Hãy dọn dẹp mặt bàn đi.",
    120: "Xe buýt đi ra ga đang vắng khách.",
    121: "Tôi đã được bạn nhờ: \"Hãy giúp mình chuyển nhà nhé\".",
    122: "Tôi đang làm việc tại bệnh viện.",
    123: "Chẳng có gì để ăn cả.",
    124: "Tôi đã tổ chức một bữa tiệc.",
    125: "Tôi đã không kịp chuyến tàu điện.",
    126: "Xe buýt đã xuất phát.",
    127: "Tháng sau bố mẹ tôi sẽ sang Nhật.",
    128: "Sáng nay đã xảy ra động đất.",
    129: "Tôi không có nhiều cơ hội nói tiếng Nhật.",
    130: "Tôi dự định năm sau sẽ về nước.",
    131: "Tôi chưa có kinh nghiệm làm việc ở công ty Nhật.",
    132: "Số người học tiếng Nhật đã tăng lên.",
    133: "Đọc bức thư xong tôi đã cảm thấy yên tâm.",
    134: "Tôi đã trao đổi với thầy giáo về chuyện ở trường.",
    135: "Xe buýt chắc chắn sắp đến rồi.",
    136: "Có lẽ sẽ không đủ thời gian.",
    137: "Anh ấy trông có vẻ đang bận / không tiện thời gian.",
    138: "Tôi đang định nhờ anh ấy công việc này.",
    139: "Ngày mai tôi sẽ đến thăm nhà thầy giáo.",
    140: "Tôi đã được thầy giáo khen.",
    141: "Tôi đã tra nghĩa của từ bằng từ điển.",
    142: "Căn phòng này rộng.",
    143: "Tôi đã chuyển hành lý sang đằng kia.",
    144: "Tàu điện đã đến muộn.",
    145: "Hôm nay tôi rảnh / thuận tiện thời gian.",
    146: "Món ăn này dở (không ngon).",
    147: "Không được đỗ xe ở đây.",
    148: "Tôi đã đặt câu hỏi cho thầy giáo.",
    149: "Anh ấy là một người tốt bụng / thân thiện.",
    150: "Bài tập về nhà đã làm xong.",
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

        option_meanings = OPTION_MEANINGS_VI.get(num)
        if not option_meanings or len(option_meanings) != 4 or any(not m.strip() for m in option_meanings):
            raise ValueError(f"Q{num}: missing or incomplete Vietnamese translations for the 4 options.")

        sentence_furigana = SENTENCE_FURIGANA.get(num, "").strip()
        if not sentence_furigana:
            raise ValueError(f"Q{num}: missing sentence_furigana.")
        stripped_base = re.sub(r"\{([^{}|]+)\|[^{}|]+\}", r"\1", sentence_furigana)
        if stripped_base != q["sentence"]:
            raise ValueError(
                f"Q{num}: sentence_furigana base mismatch: '{stripped_base}' != '{q['sentence']}'"
            )
        outside_ruby = re.sub(r"\{[^{}|]+\|[^{}|]+\}", "", sentence_furigana)
        if num == 8:
            outside_ruby = outside_ruby.replace("冷たい", "", 1)
        if KANJI_CHAR_RE.search(outside_ruby):
            raise ValueError(f"Q{num}: unannotated Kanji in sentence_furigana: '{sentence_furigana}'")

        sentence_translation_vi = SENTENCE_TRANSLATIONS_VI.get(num, "").strip()
        if not sentence_translation_vi or sentence_translation_vi.startswith("Tương đương:"):
            raise ValueError(f"Q{num}: missing or invalid Vietnamese prompt translation.")

        questions_out.append(
            {
                "number": num,
                "part": part_no,
                "part_title": part_title,
                "mondai": 4,
                "mondai_label": "Mondai 4: Tìm câu đồng nghĩa",
                "sentence": q["sentence"],
                "sentence_furigana": sentence_furigana,
                "sentence_translation_vi": sentence_translation_vi,
                "target": q["target"],
                "options": options,
                "options_meaning_vi": option_meanings,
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
