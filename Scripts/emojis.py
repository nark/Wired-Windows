#!/usr/bin/env python3
"""Takes the emojis of the Mac client into App/src/Wired.ViewModels/Emojis.cs: emojis.py path/to/EmojiLibrary.swift
The words already there stay, French ones included; a new emoji gets its Unicode name, to which French words can be added by hand."""
import os, re, sys, unicodedata
here = os.path.dirname(os.path.abspath(__file__))
target = os.path.join(here, '../App/src/Wired.ViewModels/Emojis.cs')
library, text = open(sys.argv[1], encoding='utf-8').read(), open(target, encoding='utf-8').read()

def name(emoji):
    signs = [sign for sign in emoji if sign not in '️‍' and not 0xE0000 <= ord(sign) <= 0xE007F]
    if all(0x1F1E6 <= ord(sign) <= 0x1F1FF for sign in signs): return 'flag ' + ''.join(chr(ord(sign) - 0x1F1E6 + 97) for sign in signs)
    return ' '.join(unicodedata.name(sign, '').lower() for sign in signs).strip()

row = re.compile(r'^            (\S+)\t(.+)$', re.M)
known = {}
for emoji, words in row.findall(text): known.setdefault(emoji, words)
bare = {emoji.replace('️', ''): words for emoji, words in known.items()}
count = new = 0
for kind, content in re.findall(r'EmojiSection\(id: "(\w+)", name: "[^"]*", emojis: \[(.*?)\]\)', library, re.S):
    start = text.index(f'("{kind}", Read("""\n') + len(f'("{kind}", Read("""\n')
    end = text.index('            """)),', start)
    seen, rows = set(), ''
    for emoji in re.findall(r'"([^"]+)"', content):
        if emoji in seen: continue
        seen.add(emoji); count += 1
        words = known.get(emoji) or bare.get(emoji.replace('️', ''))
        if words is None: words, new = name(emoji), new + 1
        rows += f'            {emoji}\t{words or "emoji"}\n'
    text = text[:start] + rows + text[end:]
open(target, 'w', encoding='utf-8').write(text)
print(f'{count} emojis, {new} new')
