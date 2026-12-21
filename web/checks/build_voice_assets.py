#!/usr/bin/env python3
"""构建 5.6 km 连续长局的定制多语种语音清单与口型包络（2026-12-21，v3：63 段）。
"""
# 输入：raw WAV 目录（text_to_audio_plus / audio_to_audio_plus 定制人声产物，非系统 TTS），文件名 <clip>.wav
# 输出：web/play/assets/voice/voice_manifest.json + lip_sync.json（由本脚本按 30fps 从波形计算 openness/viseme）
# 用法：python web/checks/build_voice_assets.py <raw_wav_dir> <out_dir>
# 编码：63 个 OGG 由原始 WAV 用 ffmpeg 逐条转 mono / 32000 Hz / Vorbis q4，并做响度与峰值归一化
#       （-af "loudnorm=I=-18:TP=-1.5:LRA=9,alimiter=limit=0.55:level=false:attack=5:release=80" -ar 32000 -ac 1 -c:a libvorbis -q:a 4）
#       未加 limiter 时多个片段 Ogg 解码峰值会超过 0 dBFS 被 audio-objective 判削波。
#       2026-12-21 v3 增补：7 家店英文语音（参考原店员音色）、6 街区 × 中/粤/英 主角独白（18 段）、2 处街坊吆喝 × 3 语（6 段）。
# """
import json
import math
import os
import sys
import wave
from array import array

SPEAKERS = {
    'apo': {'name': '糖水阿婆', 'role': '老街糖水铺', 'color': '#d97706', 'hair': '#d1d5db', 'skin': '#e8b98a', 'style': 'bun'},
    'xiaolin': {'name': '小林', 'role': '同事', 'color': '#0ea5e9', 'hair': '#2b1d16', 'skin': '#f0c7a4', 'style': 'ponytail'},
    'chen': {'name': '老陈', 'role': '修车摊老师傅', 'color': '#64748b', 'hair': '#1f2937', 'skin': '#c99366', 'style': 'cap'},
    'cleaner': {'name': '环卫阿姨', 'role': '侨城东清扫工', 'color': '#f97316', 'hair': '#3f3f46', 'skin': '#d9a679', 'style': 'hat'},
    'pang': {'name': '胖哥', 'role': '沙尾烧烤摊主', 'color': '#dc2626', 'hair': '#111827', 'skin': '#d4a373', 'style': 'short'},
    'landlady': {'name': '房东阿姨', 'role': '白石洲街坊', 'color': '#16a34a', 'hair': '#6b7280', 'skin': '#e3b08c', 'style': 'bun'},
    'tea_clerk': {'name': '柠檬茶店员', 'role': '农林路手打柠檬茶', 'color': '#eab308', 'hair': '#3f2a1d', 'skin': '#f2c9a7', 'style': 'ponytail'},
    'meat_shop': {'name': '牛肉丸店主', 'role': '华强北潮汕牛肉丸', 'color': '#991b1b', 'hair': '#1f2937', 'skin': '#c9956b', 'style': 'short'},
    'rice_clerk': {'name': '猪脚饭店员', 'role': '侨城东隆江猪脚饭', 'color': '#92400e', 'hair': '#111827', 'skin': '#d3a176', 'style': 'short'},
    'noodle_aunt': {'name': '肠粉王阿姨', 'role': '沙尾肠粉王', 'color': '#f59e0b', 'hair': '#374151', 'skin': '#e0b48e', 'style': 'bun'},
    'conv_clerk': {'name': '便利店夜班小哥', 'role': '沙尾 24H 便利店', 'color': '#0284c7', 'hair': '#1f2937', 'skin': '#edc4a0', 'style': 'short'},
    'bbq_pang': {'name': '烧烤胖哥', 'role': '沙尾不夜城烧烤', 'color': '#dc2626', 'hair': '#111827', 'skin': '#d4a373', 'style': 'short'},
    'me': {'name': '阿明', 'role': '下班路上的主角', 'color': '#f6b51d', 'hair': '#1f2937', 'skin': '#e8bd96', 'style': 'short'},
    'passer': {'name': '街坊阿姨', 'role': '华强北 / 沙尾路边街坊', 'color': '#0d9488', 'hair': '#4b5563', 'skin': '#e0b48e', 'style': 'bun'},
}

# (base_id, lang, speaker, kind, ref, source_url, text)
CLIPS = [
    ('story-d1', 'zh', 'apo', 'story', 'd1', 'https://aka.doubaocdn.com/s/4AMuR28V7e', '小伙子，收工啦？今天芝麻糊刚煲好，热乎乎的，喝一碗再走。'),
    ('story-d2', 'zh', 'xiaolin', 'story', 'd2', 'https://aka.doubaocdn.com/s/gdcAUdr3zz', '喂，是我小林！今晚农林路肯定堵，你顺路帮我带杯手打柠檬茶呗，明天请你喝奶茶！'),
    ('story-d3', 'zh', 'chen', 'story', 'd3', 'https://aka.doubaocdn.com/s/LVYKNIRLwx', '下雨啦，小伙子。华强北的雨棚能挡雨，前头牌坊有家潮汕牛肉丸，先喝碗热汤暖暖身子。'),
    ('story-d4', 'zh', 'cleaner', 'story', 'd4', 'https://aka.doubaocdn.com/s/KUgoFDILLx', '雨太大了，涵洞底下积水了！走旁边的高基带，稳一点，别逞强啊。'),
    ('story-d5', 'zh', 'pang', 'story', 'd5', 'https://aka.doubaocdn.com/s/zZzGVn9OdJ', '雷打得这么响，还没到家呀？过来吃串烧烤，喝口热豆浆，歇一会儿再走！'),
    ('story-d6', 'zh', 'landlady', 'story', 'd6', 'https://aka.doubaocdn.com/s/0p6dx4v7Ar', '起风了，雨也快停了。孩子，拐个弯就是白石洲村口，大榕树认得路。到家记得把窗关好。'),
    ('story-d1', 'yue', 'apo', 'story', 'd1', 'https://aka.doubaocdn.com/s/nq1Yn0DqTF', '靓仔，收工啦？今日芝麻糊啱啱煲好，热辣辣，食返碗先走啦。'),
    ('story-d2', 'yue', 'xiaolin', 'story', 'd2', 'https://aka.doubaocdn.com/s/xZ2ztiHjHO', '喂，我系小林呀！今晚农林路实塞车，你顺路帮我带杯手打柠檬茶啦，听日请你饮奶茶！'),
    ('story-d3', 'yue', 'chen', 'story', 'd3', 'https://aka.doubaocdn.com/s/NziSfsvHOu', '落雨喎，靓仔。华强北啲雨棚遮到雨，前边牌坊有间潮汕牛肉丸，饮碗热汤暖下身先啦。'),
    ('story-d4', 'yue', 'cleaner', 'story', 'd4', 'https://aka.doubaocdn.com/s/tNVo9hDybG', '雨太大喇，涵洞底积水喇！行旁边高基带，稳阵啲，唔好逞强啊。'),
    ('story-d5', 'yue', 'pang', 'story', 'd5', 'https://aka.doubaocdn.com/s/padCs8tJtN', '雷打得咁响，仲未返到屋企？埋嚟食串烧烤，饮啖热豆浆，抖下先啦！'),
    ('story-d6', 'yue', 'landlady', 'story', 'd6', 'https://aka.doubaocdn.com/s/Jlp7swmg0I', '起风喇，雨都差唔多停喇。细路，转个弯就系白石洲村口，大榕树识得路，返到屋企记得闩好窗啊。'),
    ('story-d1', 'en', 'apo', 'story', 'd1', 'https://aka.doubaocdn.com/s/VTWng1uZJO', "Hey kid, off work already? The sesame paste is fresh off the stove. Have a hot bowl before you go."),
    ('story-d2', 'en', 'xiaolin', 'story', 'd2', 'https://aka.doubaocdn.com/s/fdmAZAqRPB', "Hey, it's Xiaolin! Nonglin Road is going to be packed tonight. Could you grab me a hand-smashed lemon tea on the way? I'll buy you bubble tea tomorrow!"),
    ('story-d3', 'en', 'chen', 'story', 'd3', 'https://aka.doubaocdn.com/s/RKDsiVTopR', "It's raining, kid. The awnings in Huaqiangbei will keep you dry. There's a Chaoshan beef-ball shop by the arch. Grab a hot bowl first."),
    ('story-d4', 'en', 'cleaner', 'story', 'd4', 'https://aka.doubaocdn.com/s/5ThLjFHB3j', "The rain is pouring, and the underpass is flooded! Take the raised path beside it. Stay steady, don't rush."),
    ('story-d5', 'en', 'pang', 'story', 'd5', 'https://aka.doubaocdn.com/s/VXNRwzkskE', "Thunder's cracking like crazy and you're still not home? Come grab a skewer and some hot soy milk. Take a breather before you go!"),
    ('story-d6', 'en', 'landlady', 'story', 'd6', 'https://aka.doubaocdn.com/s/217rWQLU0Q', 'The wind is picking up and the rain is easing. The next turn is Baishizhou Village. The old banyan knows the way home. Remember to close the windows when you get in.'),
    ('shop-sugar', 'zh', 'apo', 'shop', 'sugar', 'https://aka.doubaocdn.com/s/EoNznbZuXU', '芝麻糊刚煲好，五块钱一碗，热乎乎的，吃完再走啊。'),
    ('shop-sugar', 'yue', 'apo', 'shop', 'sugar', 'https://aka.doubaocdn.com/s/qdj5C0L5N6', '芝麻糊啱啱煲好，五蚊一碗，热辣辣，食完先走啦。'),
    ('shop-tea', 'zh', 'tea_clerk', 'shop', 'tea', 'https://aka.doubaocdn.com/s/OGqgToc2FC', '手打柠檬茶好啦，少冰多糖，拿去给小林吧！'),
    ('shop-tea', 'yue', 'tea_clerk', 'shop', 'tea', 'https://aka.doubaocdn.com/s/RoSVdnksS7', '手打柠檬茶整好喇，少冰多糖，攞去俾小林啦！'),
    ('shop-ball', 'zh', 'meat_shop', 'shop', 'ball', 'https://aka.doubaocdn.com/s/qEPyJESRkN', '潮汕牛肉丸，刚出锅的，小心烫嘴！'),
    ('shop-ball', 'yue', 'meat_shop', 'shop', 'ball', 'https://aka.doubaocdn.com/s/OwuZ75SneP', '潮汕牛肉丸，啱啱出锅，小心烫口呀！'),
    ('shop-rice', 'zh', 'rice_clerk', 'shop', 'rice', 'https://aka.doubaocdn.com/s/dtPzLHDbNE', '隆江猪脚饭，卤得够入味，给你多浇一勺卤汁！'),
    ('shop-rice', 'yue', 'rice_clerk', 'shop', 'rice', 'https://aka.doubaocdn.com/s/BWv1B2IUi6', '隆江猪脚饭，卤得够入味，帮你淋多一勺卤汁！'),
    ('shop-noodle', 'zh', 'noodle_aunt', 'shop', 'noodle', 'https://aka.doubaocdn.com/s/7nev8qrcht', '鸡蛋肠粉现蒸的，滑溜溜，趁热吃！'),
    ('shop-noodle', 'yue', 'noodle_aunt', 'shop', 'noodle', 'https://aka.doubaocdn.com/s/fUxsTjz8i6', '鸡蛋肠粉现蒸嘅，滑捋捋，趁热食！'),
    ('shop-conv', 'zh', 'conv_clerk', 'shop', 'conv', 'https://aka.doubaocdn.com/s/TlRGa5oyoL', '欢迎光临，这么晚还在跑啊？热豆浆给你装好了，慢走！'),
    ('shop-conv', 'yue', 'conv_clerk', 'shop', 'conv', 'https://aka.doubaocdn.com/s/udBrEVpP8R', '欢迎光临，咁夜仲喺街跑？热豆浆帮你装好喇，慢行！'),
    ('shop-bbq', 'zh', 'bbq_pang', 'shop', 'bbq', 'https://aka.doubaocdn.com/s/sY3MRweEKc', '烤肠给你烤焦香一点，路上小心，回去早点睡！'),
    ('shop-bbq', 'yue', 'bbq_pang', 'shop', 'bbq', 'https://aka.doubaocdn.com/s/4x7gOL4XCO', '烤肠帮你烤焦香啲，路上小心，返去早啲瞓！'),
    # ---- 2026-12-21 v3：7 家店英文语音（audio_to_audio_plus 参考原店员音色，非系统 TTS） ----
    ('shop-sugar', 'en', 'apo', 'shop', 'sugar', 'https://aka.doubaocdn.com/s/x00i21r7vj', "The sesame paste is fresh off the stove, five yuan a bowl. Have it while it's hot before you go."),
    ('shop-tea', 'en', 'tea_clerk', 'shop', 'tea', 'https://aka.doubaocdn.com/s/YOGUrmz8zV', "Your hand-smashed lemon tea is ready — less ice, extra sweet. Bring it to Xiaolin!"),
    ('shop-ball', 'en', 'meat_shop', 'shop', 'ball', 'https://aka.doubaocdn.com/s/tuweE6VXUn', "Chaoshan beef balls, fresh out of the pot. Careful, they're hot!"),
    ('shop-rice', 'en', 'rice_clerk', 'shop', 'rice', 'https://aka.doubaocdn.com/s/sClShy12B3', "Longjiang braised pork rice, slow-cooked and full of flavor. Let me add an extra spoon of gravy for you!"),
    ('shop-noodle', 'en', 'noodle_aunt', 'shop', 'noodle', 'https://aka.doubaocdn.com/s/xw2ePa1Yme', "Egg rice rolls, steamed to order. Silky smooth — eat them while they're hot!"),
    ('shop-conv', 'en', 'conv_clerk', 'shop', 'conv', 'https://aka.doubaocdn.com/s/afoiyEVDiV', "Welcome in! Still riding this late? Your hot soy milk is packed. Take care!"),
    ('shop-bbq', 'en', 'bbq_pang', 'shop', 'bbq', 'https://aka.doubaocdn.com/s/TiOopU6i79', "I grilled your sausage extra crispy. Ride safe, and get home early to sleep!"),
    # ---- v3：6 街区主角独白（中 / 粤 / 英 18 段，audio_to_audio_plus 参考同一条主音色） ----
    ('mono-d1', 'zh', 'me', 'mono', 'd1', 'https://aka.doubaocdn.com/s/jqZCpQRsm5', '终于收工了。今晚不赶时间，顺着这条路，慢慢骑回白石洲。'),
    ('mono-d2', 'zh', 'me', 'mono', 'd2', 'https://aka.doubaocdn.com/s/wGF45hU3Nx', '前面是农林路，天桥底下穿过去，跟着车流慢慢走，别抢道。'),
    ('mono-d3', 'zh', 'me', 'mono', 'd3', 'https://aka.doubaocdn.com/s/oLmwc1MKU7', '华强北到了，下雨路滑，过了牌坊记得下车推行。'),
    ('mono-d4', 'zh', 'me', 'mono', 'd4', 'https://aka.doubaocdn.com/s/IU4zHGhzbX', '侨城东的暴雨真大，涵洞积水了，走旁边高基带稳一点。'),
    ('mono-d5', 'zh', 'me', 'mono', 'd5', 'https://aka.doubaocdn.com/s/QJQPL6Gkkz', '沙尾夜市还亮着灯，雷暴天，慢一点，前面的巷子窄。'),
    ('mono-d6', 'zh', 'me', 'mono', 'd6', 'https://aka.doubaocdn.com/s/tDOIGwKDwZ', '白石洲到了，村口大榕树右转，家就在巷子尽头。'),
    ('mono-d1', 'yue', 'me', 'mono', 'd1', 'https://aka.doubaocdn.com/s/PPCn7CCkcR', '终于收工啦。今晚唔赶时间，顺住呢条路，慢慢骑返白石洲。'),
    ('mono-d2', 'yue', 'me', 'mono', 'd2', 'https://aka.doubaocdn.com/s/GWcJ2hAAE3', '前面系农林路，天桥底穿过去，跟住车流慢慢行，唔好抢道。'),
    ('mono-d3', 'yue', 'me', 'mono', 'd3', 'https://aka.doubaocdn.com/s/GIbpQR1b20', '华强北到喇，落雨路滑，过咗牌坊记得落车推住行。'),
    ('mono-d4', 'yue', 'me', 'mono', 'd4', 'https://aka.doubaocdn.com/s/S3N3MVZYru', '侨城东暴雨咁大，涵洞积水喇，行旁边高基带稳阵啲。'),
    ('mono-d5', 'yue', 'me', 'mono', 'd5', 'https://aka.doubaocdn.com/s/CocxxiQc4n', '沙尾夜市仲亮紧灯，雷暴天，慢啲，前面啲巷好窄。'),
    ('mono-d6', 'yue', 'me', 'mono', 'd6', 'https://aka.doubaocdn.com/s/CFi9SSzVVQ', '白石洲到喇，村口大榕树转右，屋企就喺巷仔尽头。'),
    ('mono-d1', 'en', 'me', 'mono', 'd1', 'https://aka.doubaocdn.com/s/FZrSVG1Ttz', "Finally off work. No rush tonight — I'll just cruise back to Baishizhou along this road."),
    ('mono-d2', 'en', 'me', 'mono', 'd2', 'https://aka.doubaocdn.com/s/k6JY2e689B', "This is Nonglin Road. Go under the footbridge and ride with the flow — don't fight the traffic."),
    ('mono-d3', 'en', 'me', 'mono', 'd3', 'https://aka.doubaocdn.com/s/apkEby5ZvC', "Huaqiangbei already. The road's slippery in the rain — get off and push past the arch."),
    ('mono-d4', 'en', 'me', 'mono', 'd4', 'https://aka.doubaocdn.com/s/K7VVdtmmee', 'The rain in Qiaocheng East is heavy, and the underpass is flooded. Take the raised path beside it.'),
    ('mono-d5', 'en', 'me', 'mono', 'd5', 'https://aka.doubaocdn.com/s/pNHgKpIntY', 'Shawei night market lights are still on. Thunderstorm tonight — slow down, the alley ahead is narrow.'),
    ('mono-d6', 'en', 'me', 'mono', 'd6', 'https://aka.doubaocdn.com/s/So1OBraU3X', 'Baishizhou. Turn right at the old banyan by the village gate — home is at the end of the lane.'),
    # ---- v3：2 处街坊吆喝（中 / 粤 / 英 6 段，audio_to_audio_plus 参考同一条街坊阿姨音色） ----
    ('passer-d3', 'zh', 'passer', 'passer', 'd3', 'https://aka.doubaocdn.com/s/rmwtwkhQUq', '下雨咯——快回家吧，前面雨棚底下淋不到雨！'),
    ('passer-d3', 'yue', 'passer', 'passer', 'd3', 'https://aka.doubaocdn.com/s/5QAHcxJVxS', '落雨咯——快啲返屋企啦，前面雨棚底唔会淋湿㗎！'),
    ('passer-d3', 'en', 'passer', 'passer', 'd3', 'https://aka.doubaocdn.com/s/Q5M62Y2FVt', "It's raining! Head home quick — the awning up ahead will keep you dry!"),
    ('passer-d5', 'zh', 'passer', 'passer', 'd5', 'https://aka.doubaocdn.com/s/y8r7I0LTbf', '新鲜滚热辣的砂锅粥，最后一锅啦，过来吃碗再走！'),
    ('passer-d5', 'yue', 'passer', 'passer', 'd5', 'https://aka.doubaocdn.com/s/uMtX6RpVmy', '新鲜滚热辣嘅砂锅粥，最后一煲啦，埋嚟食碗先走啦！'),
    ('passer-d5', 'en', 'passer', 'passer', 'd5', 'https://aka.doubaocdn.com/s/WPlaPalFdL', 'Fresh hot claypot porridge, last pot of the night! Come grab a bowl before you go!'),
]


def read_mono(path):
    with wave.open(path, 'rb') as w:
        ch = w.getnchannels()
        sr = w.getframerate()
        n = w.getnframes()
        raw = w.readframes(n)
    a = array('h')
    a.frombytes(raw)
    if ch > 1:
        a = array('h', [sum(a[i:i + ch]) // ch for i in range(0, len(a), ch)])
    return a, sr


def envelope(path, fps=30):
    samples, sr = read_mono(path)
    win = max(1, sr // fps)
    n_frames = min(1200, int(len(samples) / win) + 1)
    rms_list = []
    zcr_list = []
    for i in range(n_frames):
        seg = samples[i * win:(i + 1) * win]
        if not seg:
            rms_list.append(0.0)
            zcr_list.append(0.0)
            continue
        s2 = 0
        zc = 0
        prev = 0
        for j, v in enumerate(seg):
            s2 += v * v
            if j > 0 and ((v >= 0) != (prev >= 0)):
                zc += 1
            prev = v
        rms = math.sqrt(s2 / len(seg)) / 32768.0
        rms_list.append(rms)
        zcr_list.append(zc / len(seg))
    ordered = sorted(rms_list)
    p95 = ordered[min(len(ordered) - 1, int(len(ordered) * 0.95))] or 1e-6
    floor = p95 * 0.04
    opens, shapes = [], []
    for rms, zcr in zip(rms_list, zcr_list):
        o = max(0.0, min(1.0, (rms - floor) / (p95 - floor)))
        o = round(o, 2)
        if o < 0.12:
            v = 0
        elif zcr < 0.12:
            v = 2  # 圆唇 O/U
        elif zcr < 0.26:
            v = 1  # 张嘴 A
        else:
            v = 3  # 扁唇 E/I
        opens.append(o)
        shapes.append(v)
    duration = round(len(samples) / sr, 2)
    return duration, {'fps': fps, 'open': opens, 'shape': shapes}


def main():
    if len(sys.argv) < 3:
        print('usage: build_voice_assets.py <raw_wav_dir> <out_dir>')
        sys.exit(2)
    raw_dir, out_dir = sys.argv[1], sys.argv[2]
    os.makedirs(out_dir, exist_ok=True)
    clips = []
    lips = {}
    langs = ['zh', 'yue', 'en']
    for base, lang, speaker, kind, ref, source, text in CLIPS:
        cid = f'{base}-{lang}'
        wav_path = os.path.join(raw_dir, cid + '.wav')
        if not os.path.exists(wav_path):
            print('missing', wav_path)
            continue
        dur, env = envelope(wav_path)
        lips[cid] = env
        clips.append({
            'id': cid, 'base': base, 'lang': lang, 'speaker': speaker, 'kind': kind, 'ref': ref,
            'file': cid + '.ogg', 'duration': dur, 'text': text, 'source': source,
            'frames': len(env['open']),
        })
    manifest = {
        'version': 3,
        'route': '5.6km-continuous',
        'generator': 'text_to_audio_plus / audio_to_audio_plus（定制角色人声，非系统 TTS）',
        'builtAt': '2026-12-21',
        'languages': [
            {'id': 'zh', 'label': '中文', 'button': '中/EN'},
            {'id': 'yue', 'label': '粤语', 'button': '粵'},
            {'id': 'en', 'label': 'English', 'button': 'EN'},
        ],
        'speakers': SPEAKERS,
        'clips': clips,
        'stats': {
            'clipCount': len(clips),
            'storyClips': sum(1 for c in clips if c['kind'] == 'story'),
            'shopClips': sum(1 for c in clips if c['kind'] == 'shop'),
            'monoClips': sum(1 for c in clips if c['kind'] == 'mono'),
            'passerClips': sum(1 for c in clips if c['kind'] == 'passer'),
            'totalDuration': round(sum(c['duration'] for c in clips), 2),
            'distinctSpeakers': len(set(c['speaker'] for c in clips)),
        },
    }
    with open(os.path.join(out_dir, 'voice_manifest.json'), 'w', encoding='utf-8', newline='\n') as f:
        json.dump(manifest, f, ensure_ascii=False, indent=2)
        f.write('\n')
    with open(os.path.join(out_dir, 'lip_sync.json'), 'w', encoding='utf-8', newline='\n') as f:
        json.dump({'fps': 30, 'clips': lips}, f, ensure_ascii=False, separators=(',', ':'))
        f.write('\n')
    print(json.dumps(manifest['stats'], ensure_ascii=False))


if __name__ == '__main__':
    main()