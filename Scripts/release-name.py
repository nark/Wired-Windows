#!/usr/bin/env python3
"""Says the tag of the version written in App/Directory.Build.props, such as v3.0-beta.28+55.

    python3 Scripts/release-name.py              prints it
    python3 Scripts/release-name.py --tag TAG    fails if TAG is another one, or if the build number is not set
"""
import pathlib
import re
import sys

text = (pathlib.Path(__file__).resolve().parent.parent / 'App/Directory.Build.props').read_text(encoding='utf-8')
version, build = (re.search(f'<{name}>(.*?)</{name}>', text).group(1) for name in ('WiredVersion', 'WiredBuild'))
if not re.fullmatch(r'\d+\.\d+(\.\d+)?(-beta\.\d+)?', version): sys.exit(f'{version} is neither a beta nor a final version')
tag = f'v{version}+{build}'
if sys.argv[1:2] == ['--tag']:
    if build == '0': sys.exit('WiredBuild is 0 in App/Directory.Build.props: set the build number of this release')
    if sys.argv[2] != tag: sys.exit(f'the tag is {sys.argv[2]}, and the program says {tag}')
print(tag)
