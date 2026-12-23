"""Build the offline desktop ZIP from fresh output, without copying any store data."""
import json
import plistlib
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
from zipfile import ZIP_DEFLATED, ZipFile

ROOT = Path(__file__).resolve().parents[1]
DESKTOP = ROOT / 'src/Market.Desktop'
OUTPUT = ROOT / 'publish' / 'v3'
TARGETS = ('osx-arm64', 'osx-x64', 'win-x64', 'win-arm64', 'linux-x64', 'linux-arm64')


def publish(rid, folder):
    subprocess.run([
        'dotnet', 'publish', str(DESKTOP), '-c', 'Release', '-r', rid,
        '--self-contained', 'true', '-m:1', '-p:BuildOffline=true',
        '-p:DebugType=None', '-o', str(folder), *sys.argv[1:]
    ], cwd=ROOT, check=True)
    system = rid.split('-')[0]
    executable = 'NarinPOS.exe' if system == 'win' else 'NarinPOS'
    sqlite = {'win': 'e_sqlite3.dll', 'osx': 'libe_sqlite3.dylib', 'linux': 'libe_sqlite3.so'}
    for required in (executable, sqlite[system], 'Market.Core.dll', 'narin.png','Photino.NET.dll',
                     'NarinPOS.dll', 'NarinPOS.runtimeconfig.json', 'Photino.Native.'+{'win':'dll','linux':'so','osx':'dylib'}[system]):
        if not (folder / required).is_file():
            raise RuntimeError(f'{rid} is missing {required}')
    if system == 'win' and not (folder/'WebView2Loader.dll').is_file():
        raise RuntimeError('Missing WebView2 loader')
    if system != 'win':
        (folder / executable).chmod(0o755)


def mac_bundle(folder):
    contents=folder/'Narin POS.app'/'Contents'
    files=list(folder.iterdir())
    binary=contents/'MacOS'
    binary.mkdir(parents=True)
    for f in files:
        f.rename(binary/f.name)
    (contents/'Resources').mkdir()
    shutil.copyfile(DESKTOP/'narin.icns',contents/'Resources/narin.icns')
    info=dict(CFBundleExecutable='NarinPOS',CFBundleName='Narin POS',
              CFBundleIdentifier='com.narinpos.register',CFBundlePackageType='APPL',
              CFBundleIconFile='narin.icns',CFBundleVersion='3.0.0',
              CFBundleShortVersionString='3.0.0',NSHighResolutionCapable=True)
    (contents/'Info.plist').write_bytes(plistlib.dumps(info))


def runtime_notices(folder):
    folder.mkdir(exist_ok=True)
    shutil.copyfile(ROOT/'scripts/desktop/Apache-2.0.txt',folder/'Apache-2.0.txt')
    (folder/'Photino.txt').write_text('Photino.NET 4.0.16 and Photino.Native 4.0.22, TryPhotino, Copyright (C) 2025. Licensed under Apache 2.0. See Apache-2.0.txt.')

    assets = json.loads((DESKTOP / 'obj/project.assets.json').read_text())
    packages = Path(next(iter(assets['packageFolders'])))
    dependencies = assets['project']['frameworks']['net10.0']['downloadDependencies']
    for entry in dependencies:
        name = entry['name'].lower()
        if '.app.runtime.' not in name:
            continue
        directory = packages / name / entry['version'].strip('[]').split(',')[0]
        for source in directory.iterdir():
            if source.name.upper() in ('LICENSE.TXT', 'THIRD-PARTY-NOTICES.TXT'):
                dest = folder / name / source.name
                dest.parent.mkdir(parents=True, exist_ok=True)
                dest.write_bytes(source.read_bytes())


def installer(app,work):
    """Only delete files shipped by the installer. Leave the store directory untouched."""
    paths = {Path(x) for x in ['User-guide.txt','Installation.txt','README.txt']}
    for rid in ('win-x64','win-arm64'):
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
    dest=work/'Narin-Setup-3.exe'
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
            publish(rid, folder)
            if rid.startswith('osx-'):
                mac_bundle(folder)
        runtime_notices(app / 'notices')
        shutil.copyfile(ROOT / 'README.md', app / 'README.txt')
        shutil.copyfile(ROOT/'scripts/desktop/START-HERE.txt',app/'START-HERE.txt')
        shutil.copy2(ROOT/'start.sh',app/'Start-Linux.sh')
        shutil.copy2(ROOT/"scripts/desktop/install-ubuntu.sh",app/"Install-Ubuntu.sh")

        for guide in ['User-guide','Installation']:
            shutil.copyfile(ROOT/'docs'/(guide+'.md'),app/(guide+'.txt'))
        if os.environ.get('WINDOWS_INSTALLER')=='1':
            installer(app,work)
        archive = work / 'Narin-Desktop-3.zip'
        with ZipFile(archive, 'w', ZIP_DEFLATED, compresslevel=5) as bundle:
            for path in sorted(app.rglob('*')):
                if not path.is_file():
                    continue
                if path.suffix.lower() in ('.db', '.sqlite', '.sqlite3', '.pdb') or '.db-' in path.name:
                    raise RuntimeError(f'Unexpected package file {path}')
                bundle.write(path, path.relative_to(work))
        with ZipFile(archive) as bundle:
            bad = bundle.testzip()
            if bad:
                raise RuntimeError(f'ZIP verification failed on {bad}')
        print(archive.replace(OUTPUT / archive.name))


if __name__ == '__main__':
    main()
