import zipfile,sys,pathlib,io,json,os
P=pathlib.Path
py=P(sys.base_prefix)
assert sys.version_info[:2]==(3,12)
if len(sys.argv)!=2:
 raise SystemExit("Pass the path to the release GMS template built from StickerCommand.bas.")
gms = P(sys.argv[1])
lib=io.BytesIO()
with zipfile.ZipFile(lib,'w',zipfile.ZIP_STORED) as z:
 for f in (py/'Lib').rglob('*.py'):
  r=f.relative_to(py/'Lib')
  if r.parts[0] not in ('site-packages','test','idlelib','tkinter','ensurepip','turtledemo','venv','lib2to3','unittest'):z.write(f,r.as_posix())
portable = P('bin/portable')
corel_assemblies = {'corel.interop.vgcore.dll', 'vgcore.interop.dll'}
local_files = {'python-path.txt', 'corel-version.txt'}
app_files = {
 f.relative_to(portable).as_posix(): f
 for f in portable.rglob('*')
 if f.is_file() and 'runs' not in f.relative_to(portable).parts
 and f.suffix.lower() not in ('.pdb', '.log', '.bak')
 and f.name.lower() not in corel_assemblies | local_files
}
dependencies = json.loads((portable/'StickerLayout.deps.json').read_text(encoding='utf-8-sig'))
target = dependencies['targets'][dependencies['runtimeTarget']['name']]
required = {'StickerLayout.exe', 'StickerLayout.runtimeconfig.json', 'plan_single_sticker.py'}
for library in target.values():
 for kind in ('runtime', 'native'):
  required.update(P(asset).name for asset in library.get(kind, {}))
missing = required - app_files.keys()
if missing:
 raise RuntimeError(f"Missing application or .NET files in the installer: {', '.join(sorted(missing))}")

with zipfile.ZipFile('bin/setup.zip','w',zipfile.ZIP_DEFLATED,compresslevel=5) as z:
 for name, file in app_files.items():
  z.write(file,'app/'+name)
 z.write('../LICENSE', 'app/LICENSE.txt')
 packages = P(os.environ.get('NUGET_PACKAGES') or P.home()/'.nuget/packages')
 runtime_notices = {
  'microsoft.netcore.app.runtime.win-x64': ('LICENSE.TXT', 'THIRD-PARTY-NOTICES.TXT'),
  'microsoft.windowsdesktop.app.runtime.win-x64': ('LICENSE',),
 }
 for dependency in dependencies['libraries']:
  package, version = dependency.lower().removeprefix('runtimepack.').split('/')
  for notice in runtime_notices.get(package, ()):
   z.write(packages/package/version/notice, f'app/licenses/{package}/{notice}')
 for n in ('python.exe','python312.dll','python3.dll','vcruntime140.dll','vcruntime140_1.dll','LICENSE.txt','DLLs/_decimal.pyd','DLLs/_bz2.pyd','DLLs/_lzma.pyd','DLLs/_hashlib.pyd','DLLs/libcrypto-3.dll','DLLs/_queue.pyd','DLLs/_socket.pyd','DLLs/select.pyd'):
  z.write(py/n,'app/python/'+P(n).name)
 z.writestr('app/python/python312.zip',lib.getvalue())
 z.writestr('app/python/python312._pth','python312.zip\n.\n')
 z.write(gms, 'OpenBotStickerLayout.gms')
 z.write('../deliverables/Иконка-раскладка-ряд.ico','app/Sticker.ico')
