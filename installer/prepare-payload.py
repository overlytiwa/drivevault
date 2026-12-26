import hashlib, shutil, pathlib, sys, json
ui, engine, dst, include = map(pathlib.Path, sys.argv[1:])
if dst.exists():
    raise SystemExit("Use a fresh payload directory.")
dst.mkdir(parents=True)
def digest(path): return hashlib.sha256(path.read_bytes()).hexdigest()
for source, base in ((ui, dst), (engine, dst/"engine")):
    for p in source.rglob("*"):
        if not p.is_file() or p.suffix.lower()==".pdb": continue
        relative=p.relative_to(source)
        target=base/relative
        target.parent.mkdir(parents=True,exist_ok=True)
        if target.exists() and digest(target)!=digest(p):
            raise SystemExit(f"Runtime mismatch: {relative}. Refusing to merge incompatible native runtimes.")
        if not target.exists(): shutil.copy2(p,target)
root=pathlib.Path(__file__).resolve().parent.parent
shutil.copy2(root/"README-installer.txt",dst/"README.txt")
files=sorted((p for p in dst.rglob("*") if p.is_file()))
dirs=sorted((p for p in dst.rglob("*") if p.is_dir()), key=lambda p:len(p.parts),reverse=True)
def win(p): return str(p.relative_to(dst)).replace("/","\\")
include.write_text("\n".join([f'Delete "$INSTDIR\\{win(p)}"' for p in files]+[f'RMDir "$INSTDIR\\{win(p)}"' for p in dirs])+"\n",encoding="utf-8")
print(f"Payload: {len(files)} files, {sum(p.stat().st_size for p in files):,} bytes")
