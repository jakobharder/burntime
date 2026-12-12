"""Rendered smoke test. Run with python3 scripts/playtest-test.py."""
from contextlib import contextmanager
from collections import Counter
import json
from pathlib import Path
import subprocess
import sys

from playtest import launch


@contextmanager
def session(fixture=None):
    cmd = launch(fixture=fixture, skip_build=fixture is not None or '--skip-build' in sys.argv)
    with subprocess.Popen(cmd, stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True) as game:
        def send(command=''):
            if command:
                print(command, file=game.stdin, flush=True)
            view = json.loads(game.stdout.readline())
            print(command or 'startup', '->', view['scene'], view.get('modal', ''))
            assert 'error' not in view, view
            return view

        yield send
        print('quit', file=game.stdin, flush=True)
        assert game.wait(timeout=10) == 0
    log = (Path(cmd[3]) / 'resources.log').read_text()
    warnings = [line for line in log.splitlines() if '[warning]' in line]
    assert not warnings, warnings


with session() as send:
    assert send()['scene'] == 'IntroScene'
    assert send('press Primary')['scene'] == 'MenuScene'
    start = send('click startButton')
    assert start['modal'] == 'ManualWindow'
    assert send('read')['text']
    world = send('pad B')
    assert world['scene'] == 'MapScene' and 'modal' not in world
    assert send('right view')['modal'] == 'MenuWindow'
    assert send('press Back')['scene'] == 'MapScene'
    before = send('save')['player']
    assert send('health 71')['player']['Health'] == 71
    assert 'item_spring' in send('give item_spring')['player']['items']
    assert send(f"click entrance{before['entrance']}")['scene'] == 'LocationScene'
    bag = send('press Inventory')
    assert bag['scene'] == 'InventoryScene'
    assert send('observe')['frame'] == bag['frame']
    selected = send('tap item_spring')
    assert any(t['text'] == 'item_spring' and t['focused'] for t in selected['controls'])
    assert 'item_spring' not in send('tap item_spring')['player']['items']
    assert send('key Escape')['scene'] == 'LocationScene'
    assert send('restore')['player'] == before
    assert send('press Statistics')['scene'] == 'StatisticsScene'
    assert send('read')['text']
    assert send('press Back')['scene'] == 'MapScene'
    turn = send('hold NextTurn 45')
    assert turn['player']['Day'] > before['Day'], turn
    image = Path(send('screenshot')['screenshot'])
    assert image.read_bytes().startswith(b'\x89PNG')
    assert send('click Nirvana')['player']['location'] == 'Nirvana'
    assert send('click Anif')['player']['location'] == 'Anif'
    saves = image.parent / 'user' / 'saves'
    assert len(list(saves.glob('autosave-*.sav'))) == 2


def slot(view, group, item):
    return next(t['id'] for t in view['controls'] if t['id'].startswith(group + '.') and t['text'] == item)


with session('trader') as send:
    shop = send()
    assert shop['scene'] == 'TraderScene'
    item = next(t for t in shop['controls'] if t['id'].startswith('inventory.grid.'))
    offer = send('click ' + item['id'])
    assert any(t['id'].startswith('exchangeBottom.') and t['text'] == item['text'] for t in offer['controls']), offer
    stored = send('right ' + slot(offer, 'inventory', 'item_bottle'))
    assert 'item_bottle' not in stored['player']['items']
    left = send('pad B')
    assert Counter(left['player']['items']) == Counter(shop['player']['items'])

with session('trader') as send:
    send()
    send('give item_full_canteen')
    full = send('give item_trap')['player']['items']
    send('right item_snake')
    send('click item_trap')
    offer = send('click item_rags')
    send('click ' + slot(offer, 'inventoryTrader', 'item_bottle'))
    send('click ' + slot(offer, 'temporarySpace', 'item_snake'))
    # Taking the snake back invalidates a previously acceptable two-for-one deal.
    assert Counter(send('press Action')['player']['items']) == Counter(full)
    send('right item_snake')
    bought = send('press Action')['player']['items']
    assert Counter(bought + ['item_snake', 'item_trap']) == Counter(full + ['item_rags', 'item_bottle'])
    assert send('key Escape')['scene'] == 'LocationScene'
    ground = send('press Inventory')
    assert any(t['text'] == 'item_snake' for t in ground['controls']), ground
