import zipfile,sys,pathlib,io
P=pathlib.Path
py=P(sys.base_prefix)
assert sys.version_info[:2]==(3,12)
lib=io.BytesIO()
with zipfile.ZipFile(lib,'w',zipfile.ZIP_STORED) as z:
 for f in (py/'Lib').rglob('*.py'):
  r=f.relative_to(py/'Lib')
  if r.parts[0] not in ('site-packages','test','idlelib','tkinter','ensurepip','turtledemo','venv','lib2to3','unittest'):z.write(f,r.as_posix())
with zipfile.ZipFile('bin/setup.zip','w',zipfile.ZIP_DEFLATED,compresslevel=5) as z:
 for f in P('bin/portable').rglob('*'):
  if f.is_file() and 'runs' not in f.parts and f.suffix not in ('.pdb','.log','.bak') and f.name!='python-path.txt':z.write(f,'app/'+f.relative_to('bin/portable').as_posix())
 for n in ('python.exe','python312.dll','python3.dll','vcruntime140.dll','vcruntime140_1.dll','LICENSE.txt','DLLs/_decimal.pyd','DLLs/_bz2.pyd','DLLs/_lzma.pyd','DLLs/_hashlib.pyd','DLLs/libcrypto-3.dll','DLLs/_queue.pyd','DLLs/_socket.pyd','DLLs/select.pyd'):
  z.write(py/n,'app/python/'+P(n).name)
 z.writestr('app/python/python312.zip',lib.getvalue())
 z.writestr('app/python/python312._pth','python312.zip\n.\n')
 z.write(P.home()/'AppData/Roaming/Corel/CorelDRAW Graphics Suite 2026/Draw/GMS/OpenBotStickerLayout.gms','OpenBotStickerLayout.gms')
 z.write('../deliverables/Иконка-раскладка-ряд.ico','app/Sticker.ico')
