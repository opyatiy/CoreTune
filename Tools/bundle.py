"""Build a Windows x64 release from the Git index or the exported source archive."""
from pathlib import Path
import hashlib
import json
import shutil
import subprocess
import sys
import tempfile
import zipfile

root = Path(__file__).resolve().parents[1]
setup = 'EqualizerAPO-x64-1.4.2.exe'
upstream = 'EqualizerAPO-src-1.4.2.zip'
expected = {
    setup: '7403be7427bbe1936a40dded082829b6e217fc4f5990fee5cba501f0ae055afa',
    upstream: 'bacd5c78be71f3aaab010684ab39f0e5c1bbb45fcd75cbb92c103a145a731dc4',
}

def digest(path):
    with path.open('rb') as f:
        return hashlib.file_digest(f, 'sha256').hexdigest()

def run(*args, cwd=root):
    subprocess.run(args, cwd=cwd, check=True)

def bundle(inputs, out):
    out.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='CoreTune-build-') as name:
        stage = Path(name)
        src = stage / 'src'
        src.mkdir()
        if (root / '.git').exists():
            run('git', 'diff', '--exit-code', '--quiet')
            run('git', 'checkout-index', '--all', '--prefix='+src.as_posix()+'/')
        else:
            for entry in (root / 'CoreTune-files.txt').read_text('utf8').splitlines():
                if not (root / entry).resolve().is_relative_to(root) or '..' in Path(entry).parts:
                    raise ValueError(entry)
                (src / entry).parent.mkdir(parents=True, exist_ok=True)
                shutil.copyfile(root / entry, src / entry)
        files = sorted(p.relative_to(src).as_posix() for p in src.rglob('*') if p.is_file())
        if any(Path(f).suffix.lower() in {'.exe','.dll','.pfx','.log','.zip','.key'} or
               Path(f).name in {'Personal.cs','settings.json','.env'} for f in files):
            raise ValueError('Check the release file list')
        for item, sha in expected.items():
            original = inputs / item
            if item == upstream and not original.exists():
                original = root / upstream
            shutil.copyfile(original, stage / item)
            if digest(stage / item) != sha:
                raise ValueError('Invalid SHA-256 for '+item)
        run('dotnet', 'run', '--project', 'Tests/Checks.csproj', '-c', 'Release', cwd=src)
        project = 'CoreTune/CoreTune.csproj'
        run('dotnet','restore',project,'-r','win-x64','-p:SelfContained=true',cwd=src)
        assets = json.loads((src/'CoreTune/obj/project.assets.json').read_text('utf-8-sig'))
        packs = {p['name'].lower():p['version'] for p in
                 next(iter(assets['project']['frameworks'].values()))['downloadDependencies']}
        def dependency(name, file):
            for directory in assets['packageFolders']:
                path = Path(directory)/name/packs[name].strip('[]').split(',')[0]/file
                if path.exists():
                    return path
            raise FileNotFoundError(file)
        archive = stage/'CoreTune-4.3-sources.zip'
        with zipfile.ZipFile(archive,'w',zipfile.ZIP_DEFLATED,compresslevel=8) as z:
            for entry in files:
                z.write(src/entry,entry)
            z.writestr('CoreTune-files.txt','\n'.join(files)+'\n')
            z.write(stage/upstream,upstream,compress_type=zipfile.ZIP_STORED)
            with zipfile.ZipFile(stage/upstream) as apo:
                z.writestr('EqualizerAPO-License.txt',apo.read('License.txt'))
            for notice in ['LICENSE.TXT','THIRD-PARTY-NOTICES.TXT']:
                z.write(dependency('microsoft.netcore.app.runtime.win-x64',notice),'dotnet/'+notice)
            z.write(dependency('microsoft.windowsdesktop.app.runtime.win-x64','LICENSE'),'dotnet/Desktop-LICENSE')
        with zipfile.ZipFile(archive) as check:
            if check.testzip() is not None:
                raise ValueError('Damaged source archive')
        run('dotnet','publish',project,'-c','Release','-r','win-x64','--self-contained','true',
            '--no-restore','-p:ApoBundle='+str(stage),'-p:EnableCompressionInSingleFile=true',
            '-o',str(stage/'bin'),cwd=src)
        exe = stage/'bin/CoreTune.exe'
        run(str(exe),'--verify-bundle',cwd=stage)
        files = [out/'CoreTune-4.3-win-x64.exe',out/archive.name]
        shutil.copyfile(exe,files[0])
        shutil.copyfile(archive,files[1])
        hashes = ''.join(digest(p)+'  '+p.name+'\n' for p in files)
        (out/'SHA256SUMS.txt').write_text(hashes, encoding='ascii')
        print(hashes)

if __name__ == '__main__':
    if len(sys.argv) != 3:
        sys.exit('Usage: python Tools/bundle.py <APO input folder> <output folder>')
    bundle(Path(sys.argv[1]).resolve(), Path(sys.argv[2]).resolve())
