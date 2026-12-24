"""Publish the native Windows installer from clean, temporary build folders."""
import json
import struct
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile


ROOT = Path(__file__).resolve().parents[1]
DESKTOP = ROOT / 'src/Market.Windows'
OUTPUT = ROOT / 'publish'
TARGETS = ('win-x86', 'win-x64', 'win-arm64')


def publish(rid, folder, artifacts):
    subprocess.run([
        'dotnet', 'publish', str(DESKTOP), '-c', 'Release', '-r', rid,
        '--self-contained', 'true', '-m:1', '-p:BuildOffline=true',
        '-p:DebugType=None', '--artifacts-path', str(artifacts), '-o', str(folder), *sys.argv[1:]
    ], cwd=ROOT, check=True)
    required = ('NarinPOS.exe', 'NarinPOS.dll', 'Market.Core.dll', 'PresentationFramework.dll',
                'PresentationCore.dll', 'WindowsBase.dll', 'e_sqlite3.dll', 'coreclr.dll',
                'NarinPOS.runtimeconfig.json', 'NarinPOS.deps.json')
    for name in required:
        if not (folder/name).is_file():
            raise RuntimeError(f'{rid} is missing {name}')
    for path in folder.rglob('*'):
        if (any(token in path.name.lower() for token in ('webview','photino','kestrel','.db-')) or
                path.suffix.lower() in ('.db','.sqlite','.sqlite3','.pdb','.js','.html','.css')):
            raise RuntimeError(f'Unexpected file in Windows build: {path}')
    machine={'win-x86':0x14c, 'win-x64':0x8664, 'win-arm64':0xaa64}[rid]
    for name in ('NarinPOS.exe','coreclr.dll','e_sqlite3.dll'):
        binary=(folder/name).read_bytes()
        pe=struct.unpack_from('<I',binary,60)[0]
        if binary[pe:pe+4]!=bytes([80,69,0,0]) or struct.unpack_from('<H',binary,pe+4)[0]!=machine:
            raise RuntimeError(f'Incorrect architecture for {rid}/{name}')


def runtime_notices(folder, artifacts):
    folder.mkdir(exist_ok=True)
    assets = json.loads((artifacts / 'obj/Market.Windows/project.assets.json').read_text())
    packages = Path(next(iter(assets['packageFolders'])))
    dependencies = next(iter(assets['project']['frameworks'].values()))['downloadDependencies']
    for entry in dependencies:
        name = entry['name'].lower()
        if '.app.runtime.' not in name or 'aspnetcore' in name:
            continue
        directory = packages / name / entry['version'].strip('[]').split(',')[0]
        for source in directory.iterdir():
            if source.name.upper() in ('LICENSE','LICENSE.TXT','THIRD-PARTY-NOTICES.TXT'):
                dest = folder / name / source.name
                dest.parent.mkdir(parents=True, exist_ok=True)
                dest.write_bytes(source.read_bytes())


def installer(app,work):
    """Only delete files shipped by the installer. Leave the store directory untouched."""
    paths = {Path(x) for x in ['User-guide.txt','Installation.txt','README.txt']}
    for rid in TARGETS:
        folder=app / 'app' / rid
        paths.update(f.relative_to(folder) for f in folder.rglob('*') if f.is_file())
    paths.update(f.relative_to(app) for f in (app/'notices').rglob('*') if f.is_file())
    manifest=work/'uninstall.nsh'
    directories={d for f in paths for d in f.parents if d!=Path('.')}
    with manifest.open('w') as out:
        for path in sorted(paths):
            out.write(f'Delete "$INSTDIR\\{path.as_posix().replace("/",chr(92))}"\n')
        for path in sorted(directories,key=lambda p:-len(p.parts)):
            out.write(f'RMDir "$INSTDIR\\{path.as_posix().replace("/",chr(92))}"\n')
    dest=work/'Narin-Setup.exe'
    subprocess.run([os.environ.get('MAKENSIS','makensis'),'-V3',f'-DOUT={dest}',f'-DBUNDLE={app}',
                    f'-DMANIFEST={manifest}',str(ROOT/'scripts/windows.nsi')], check=True)
    print(dest.replace(OUTPUT/dest.name))


def main():
    OUTPUT.mkdir(parents=True,exist_ok=True)
    with tempfile.TemporaryDirectory(dir=OUTPUT) as temporary:
        work = Path(temporary)
        app = work / 'Narin-POS'
        app.mkdir()
        for rid in TARGETS:
            folder = app / 'app' / rid
            publish(rid, folder, work / 'artifacts')
        runtime_notices(app/'notices', work / 'artifacts')
        shutil.copyfile(ROOT/'README.md',app/'README.txt')
        for guide in ['User-guide','Installation']:
            shutil.copyfile(ROOT/'docs'/(guide+'.md'),app/(guide+'.txt'))
        installer(app,work)


if __name__ == '__main__':
    main()
