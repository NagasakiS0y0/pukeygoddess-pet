"""Build an Apple Silicon drag-install DMG from the already signed local app.

Install the packaging dependencies locally with:
python3 -m pip install --target dist/dmg-tools dmgbuild==2.0.0
"""
import hashlib
import os
from pathlib import Path
import plistlib
import shutil
import subprocess
import sys
import tempfile
from contextlib import contextmanager
from importlib.resources import files

root = Path(__file__).resolve().parent
dist = root / 'dist'
sys.path.insert(0, str(dist / 'dmg-tools'))
from ds_store import DSStore
from mac_alias import Alias

app = dist / 'PukeyGoddessPet.app'
info = plistlib.loads((app / 'Contents/Info.plist').read_bytes())
version = info['CFBundleShortVersionString']
output = dist / f'PukeyGoddessPet-{version}-macOS-arm64.dmg'
volume = '樊醺儿桌宠'
locations = {app.name:(150,116), 'Applications':(490,116)}

def run(*args):
    subprocess.run(args, check=True)

@contextmanager
def mounted(image, target, mode):
    run('hdiutil','attach',image,mode,'-nobrowse','-noautoopen','-mountpoint',target)
    try:
        yield target
    finally:
        run('hdiutil','detach',target)

def layout(folder):
    alias = Alias.for_file(str(folder / '.background.tiff'))
    with DSStore.open(str(folder / '.DS_Store'), 'w+') as db:
        db['.']['vSrn'] = ('long',1)
        db['.']['icvl'] = (b'type','icnv')
        db['.']['bwsp'] = dict(WindowBounds='{{160, 160}, {640, 264}}',
            ShowStatusBar=False, ShowToolbar=False, ShowSidebar=False,
            ShowTabView=False, ShowPathbar=False, ContainerShowSidebar=False)
        db['.']['icvp'] = dict(viewOptionsVersion=1, backgroundType=2,
            backgroundImageAlias=alias.to_bytes(), gridOffsetX=0.0, gridOffsetY=0.0,
            gridSpacing=100.0, arrangeBy='none', showIconPreview=True,
            showItemInfo=False, labelOnBottom=True, textSize=14.0, iconSize=118.0,
            scrollPositionX=0.0, scrollPositionY=0.0)
        for name, pos in locations.items():
            db[name]['Iloc'] = pos

run('codesign','--verify','--strict',app)
run('lipo',app/'Contents/MacOS'/info['CFBundleExecutable'],'-verify_arch','arm64')
with tempfile.TemporaryDirectory(prefix='install-',dir=dist) as work:
    folder = Path(work)
    stage, mount = folder/'stage', folder/'mnt'
    stage.mkdir()
    writable, final = folder/'working.dmg', folder/'release.dmg'
    run('ditto','--norsrc','--noextattr','--noacl',app,stage/app.name)
    (stage/'Applications').symlink_to('/Applications')
    shutil.copyfile(root.parent/'LICENSE',stage/'.LICENSE.txt')
    arrow = files('dmgbuild').joinpath('resources/builtin-arrow.tiff')
    (stage/'.background.tiff').write_bytes(arrow.read_bytes())
    shutil.copyfile(root/'AppIcon.icns',stage/'.VolumeIcon.icns')
    run('hdiutil','create','-quiet','-fs','HFS+','-volname',volume,'-format','UDRW',
        '-srcfolder',stage,'-size','48m',writable)
    with mounted(writable,mount,'-readwrite') as disk:
        layout(disk)
        run('SetFile','-a','C',disk)
    run('hdiutil','convert',writable,'-format','UDZO','-o',final,'-quiet')
    run('hdiutil','verify','-quiet',final)
    with mounted(final,mount,'-readonly') as disk:
        assert os.readlink(disk/'Applications') == '/Applications'
        assert {p.name for p in disk.iterdir() if not p.name.startswith('.')} == set(locations)
        with DSStore.open(str(disk/'.DS_Store'),'r') as db:
            for name,pos in locations.items():
                assert db[name]['Iloc'] == pos
        installed = folder/'Applications'/app.name
        run('ditto',disk/app.name,installed)
        run('codesign','--verify','--strict',installed)
        run('diff','-qr',app,installed)
    final.replace(output)
print(output.name, output.stat().st_size, hashlib.sha256(output.read_bytes()).hexdigest())
