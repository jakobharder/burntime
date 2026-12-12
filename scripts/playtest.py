"""Interactive rendered playtest. Send one command per line, receive one JSON view.

observe | read (drawn text) | step FRAMES (60/s) | screenshot | quit
click/right/hover/tap/long TARGET | drag FROM TO | wheel TARGET DELTA
press ACTION | hold ACTION FRAMES | key Enter | pad A | text NAME
give ITEM_ID | health 1..100 | supplies FOOD WATER | save (map/location) | restore (reload last save)
TARGET is a control id, unique one-word label or game coordinate x,y.
"""
import argparse
import os
from pathlib import Path
import subprocess
import sys
import uuid

root = Path(__file__).resolve().parents[1]
build = root / 'artifacts/playtest'


def launch(seed=123, fixture=None, skip_build=False):
    if not skip_build:
        subprocess.run(['dotnet', 'build', 'source/Burntime.MonoGame/Burntime.MonoGame.csproj',
                        '-c', 'Debug', '--artifacts-path', build / 'sdk', '-o', build / 'app',
                        '--disable-build-servers', '--maxcpucount:1', '-clp:ErrorsOnly;Summary'],
                       cwd=root, stdout=sys.stderr, check=True)
    output = build / uuid.uuid4().hex[:12]
    print(output, file=sys.stderr)
    return ['dotnet', str(build / 'app/Burntime.dll'), '--playtest', str(output), str(seed),
            *([fixture] if fixture else [])]


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--seed', type=int, default=123)
    parser.add_argument('--fixture', help='fixed scene setup without turn processing, e.g. trader, inventory, room')
    parser.add_argument('--skip-build', action='store_true')
    cmd = launch(**vars(parser.parse_args()))
    os.chdir(root)
    os.execvp(cmd[0], cmd)
