import json, pathlib, subprocess, tempfile, sys, os, hashlib
engine=sys.argv[1:]
with tempfile.TemporaryDirectory(prefix='drivevault-test-') as td:
    t=pathlib.Path(td)
    root=t/'inputs'; root.mkdir()
    (root/'nested').mkdir(); (root/'nested'/'a.txt').write_text('first')
    lone=t/'individual.txt'; lone.write_text('individual')
    drive=t/'external'; drive.mkdir()
    cfg=t/'config.json'
    def run(*args,ok=True):
        p=subprocess.run(engine+[str(cfg)]+[str(x) for x in args],capture_output=True,text=True)
        d=json.loads(p.stdout)
        assert d['ok']==ok,(args,p.stdout,p.stderr)
        return d.get('result',d.get('error'))
    assert run('status')['sources']==[]
    run('add',root,lone)
    state=run('destination',drive)
    store=pathlib.Path(state['resolved'])
    assert state['connected'] and len(state['sources'])==2
    assert run('backup')['lastSuccess']
    first=run('snapshots')[0]
    assert first['files']==2 and first['errors']==0
    n=len(list((store/'content').glob('*/*')))
    run('backup')
    assert len(list((store/'content').glob('*/*')))==n
    (root/'nested'/'a.txt').write_text('second')
    lone.unlink()
    result=run('backup')
    assert result['errors'] and 'Partial' in result['message']
    second=run('snapshots')[0]
    assert second['files']==1 and second['errors']==1
    assert len(list((store/'content').glob('*/*')))==n+1
    restore=t/'restore';restore.mkdir()
    assert run('restore',first['id'],restore)['restored']==2
    assert sorted(p.read_text() for p in restore.rglob('*.txt'))==['first','individual']
    run('restore',first['id'],restore,ok=False)
    marker=store/'vault.id'
    token=marker.read_text();marker.write_text('wrong')
    assert not run('status')['connected']
    run('backup',ok=False)
    marker.write_text(token)
    assert run('status')['connected']
    run('add',store,ok=False)
    run('destination',root,ok=False)
    (root/'nested'/'a.txt').write_text('second')
    blob=store/'content'/hashlib.sha256(b'second').hexdigest()[:2]/hashlib.sha256(b'second').hexdigest()
    blob.write_text('corrupt')
    r=run('backup')
    assert any('integrity' in x for x in r['errors'])
    assert (root/'nested'/'a.txt').read_text()=='second'
    print('PASS: folder + individual file, incremental versions, missing source, restore no overwrite, wrong destination marker, overlap safety, corrupted content, source preserved')
