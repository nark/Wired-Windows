#!/usr/bin/env python3
"""Writes the two Resources.resw from texts.tsv (key, English, French), so that no language misses a text."""
from pathlib import Path
from xml.sax.saxutils import escape
import sys
here = Path(__file__).resolve().parent
rows = [line.split("\t") for line in (here / "texts.tsv").read_text(encoding="utf-8").splitlines() if line and not line.startswith("#")]
for row in rows:
    if len(row) != 3 or not all(row): sys.exit(f"three texts expected: {row}")
keys = [row[0] for row in rows]
if len(set(keys)) != len(keys): sys.exit(f"twice: {sorted(k for k in set(keys) if keys.count(k) > 1)}")
HEAD = """<?xml version="1.0" encoding="utf-8"?>
<!-- Written by Strings/make.py from Strings/texts.tsv. Do not edit. -->
<root>
  <resheader name="resmimetype"><value>text/microsoft-resx</value></resheader>
  <resheader name="version"><value>2.0</value></resheader>
  <resheader name="reader"><value>System.Resources.ResXResourceReader, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value></resheader>
  <resheader name="writer"><value>System.Resources.ResXResourceWriter, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value></resheader>
"""
stale = False
for column, language in ((1, "en-US"), (2, "fr-FR")):
    text = HEAD + "".join(f'  <data name="{escape(r[0])}" xml:space="preserve"><value>{escape(r[column])}</value></data>\n' for r in rows) + "</root>\n"
    path = here / language / "Resources.resw"
    if not path.exists() or path.read_text(encoding="utf-8") != text:
        stale = True
        if "--check" not in sys.argv: path.parent.mkdir(exist_ok=True); path.write_text(text, encoding="utf-8")
if "--check" in sys.argv: sys.exit(stale)
