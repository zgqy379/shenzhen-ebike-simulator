#!/usr/bin/env python3
"""合并：未改动 59 句保留原始 manifest/lip_sync 条目，4 段新句用重建结果；重算统计。"""
import json
import os

BAK = r'E:\深圳电鸡模拟器\web\checks\_voice_rebuild'
OUT = r'E:\深圳电鸡模拟器\web\play\assets\voice'
CHANGED = {'story-d5-yue', 'shop-ball-yue', 'shop-rice-yue', 'shop-conv-yue'}

orig_vm = json.load(open(os.path.join(BAK, 'voice_manifest.orig.json'), encoding='utf-8'))
new_vm = json.load(open(os.path.join(BAK, 'out', 'voice_manifest.json'), encoding='utf-8'))
orig_lip = json.load(open(os.path.join(BAK, 'lip_sync.orig.json'), encoding='utf-8'))
new_lip = json.load(open(os.path.join(BAK, 'out', 'lip_sync.json'), encoding='utf-8'))

new_clips = {c['id']: c for c in new_vm['clips']}
merged_clips = []
for c in orig_vm['clips']:
    if c['id'] in CHANGED:
        merged_clips.append(new_clips[c['id']])
    else:
        merged_clips.append(c)

orig_vm['clips'] = merged_clips
orig_vm['stats'] = {
    'clipCount': len(merged_clips),
    'storyClips': sum(1 for c in merged_clips if c['kind'] == 'story'),
    'shopClips': sum(1 for c in merged_clips if c['kind'] == 'shop'),
    'monoClips': sum(1 for c in merged_clips if c['kind'] == 'mono'),
    'passerClips': sum(1 for c in merged_clips if c['kind'] == 'passer'),
    'totalDuration': round(sum(c['duration'] for c in merged_clips), 2),
    'distinctSpeakers': len({c['speaker'] for c in merged_clips}),
}

for cid in CHANGED:
    orig_lip['clips'][cid] = new_lip['clips'][cid]

with open(os.path.join(OUT, 'voice_manifest.json'), 'w', encoding='utf-8', newline='\n') as f:
    json.dump(orig_vm, f, ensure_ascii=False, indent=2)
    f.write('\n')
with open(os.path.join(OUT, 'lip_sync.json'), 'w', encoding='utf-8', newline='\n') as f:
    json.dump(orig_lip, f, ensure_ascii=False, separators=(',', ':'))
    f.write('\n')

print('stats', json.dumps(orig_vm['stats'], ensure_ascii=False))
for c in merged_clips:
    if c['id'] in CHANGED:
        print(c['id'], c['duration'], c['frames'], c['text'])
