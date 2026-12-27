"""Disposable end-to-end engine tests. Pass path to the engine executable or dotnet + DLL."""
import datetime, hashlib, json, os, pathlib, subprocess, sys, tempfile
engine=sys.argv[1:]
assert engine,'Usage: smoke.py [dotnet] path-to-engine'
with tempfile.TemporaryDirectory(prefix='drivevault-test-') as td:
    t=pathlib.Path(td)
    root=t/'inputs';root.mkdir()
    (root/'nested').mkdir()
    text=('first version of a source file\n'*4000).encode()
    data=root/'nested'/'a.txt';data.write_bytes(text)
    lone=t/'individual.txt';lone.write_text('individual')
    empty=root/'empty.txt';empty.touch()
    randomfile=root/'incompressible.bin';randomfile.write_bytes(os.urandom(65000))
    outside=t/'unselected.txt';outside.write_text('must never be included')
    d1=t/'external1';d1.mkdir();d2=t/'external2';d2.mkdir()
    cfg=t/'config.json'
    def run(*args,ok=True,config=cfg):
        p=subprocess.run(engine+[str(config)]+[str(x) for x in args],capture_output=True,text=True)
        d=json.loads(p.stdout)
        assert d['ok']==ok,(args,p.stdout,p.stderr)
        return d.get('result',d.get('error'))
    assert run('status')['sources']==[]
    run('add',root,lone)
    s=run('destination',d1);v1=s['destinations'][0];store1=pathlib.Path(v1['resolved'])
    s=run('destination',d2);v2=s['destinations'][1];store2=pathlib.Path(v2['resolved'])
    assert len(s['destinations'])==2 and all(d['connected'] for d in s['destinations'])
    s=run('backup');assert all(d['lastSuccess'] for d in s['destinations'])
    hist=run('snapshots');assert len(hist)==2 and all(s['files']==4 and s['errors']==0 for s in hist)
    first={x['destinationToken']:x for x in hist}
    h=hashlib.sha256(text).hexdigest()
    for store in (store1,store2):
        pack=store/'content'/h[:2]/(h+'.pack')
        assert pack.is_dir() and sum(x.stat().st_size for x in pack.iterdir())<len(text)//10
    n=[len(list((p/'content').glob('*/*'))) for p in (store1,store2)]
    run('backup');assert [len(list((p/'content').glob('*/*'))) for p in (store1,store2)]==n
    # Simulate unplug by removing the marker from only one vault. Other drive must continue.
    marker=store2/'vault.id';token=marker.read_text();marker.write_text('wrong')
    data.write_text('second')
    s=run('backup');assert s['destinations'][0]['connected'] and not s['destinations'][1]['connected']
    second=next(x for x in run('snapshots') if x['destinationToken']==v1['token'])
    marker.write_text(token)
    # A due run only processes the drive whose last successful backup is old.
    raw=json.loads(cfg.read_text());old='2020-01-01T00:00:00+00:00';raw['destinations'][1]['lastSuccess']=old;raw['destinations'][1]['lastAttempt']=old;cfg.write_text(json.dumps(raw))
    n1=len(list((store1/'snapshots').glob('*.json')));n2=len(list((store2/'snapshots').glob('*.json')))
    run('backup-due');assert len(list((store1/'snapshots').glob('*.json')))==n1 and len(list((store2/'snapshots').glob('*.json')))==n2+1
    # Verify exact old copies, empty and incompressible data; unselected file never included.
    restored=t/'restore';restored.mkdir()
    assert run('restore',v2['token'],first[v2['token']]['id'],restored)['restored']==4
    assert next(restored.rglob('a.txt')).read_bytes()==text
    assert next(restored.rglob('empty.txt')).stat().st_size==0
    assert next(restored.rglob('incompressible.bin')).read_bytes()==randomfile.read_bytes()
    assert not list(restored.rglob('unselected.txt'))
    run('restore',v2['token'],first[v2['token']]['id'],restored,ok=False)
    run('add',store1,ok=False);run('destination',root,ok=False)
    # Exported driver package input is a separate, explicit snapshot, never a selected source.
    packaged=t/'Windows Drivers';packaged.mkdir();(packaged/'driver.inf').write_text('[Version]\n')
    (packaged/'driver.sys').write_bytes(b'fake driver test content only')
    prior=run('status');dr=run('backup-drivers',packaged);assert dr['completed']==2 and not dr['errors']
    assert run('status')['sources']==prior['sources']
    assert [d['lastSuccess'] for d in run('status')['destinations']]==[d['lastSuccess'] for d in prior['destinations']]
    ds=next(s for s in run('snapshots') if s['kind']=='drivers')
    drout=t/'driverrestore';drout.mkdir();assert run('restore',ds['destinationToken'],ds['id'],drout)['restored']==2
    assert next(drout.rglob('driver.inf')).read_text()=='[Version]\n'
    # Legacy v2 archive and config can be reattached and restored after reinstall.
    legacy=t/'legacy';legacy.mkdir();ltoken='d'*32;(legacy/'vault.id').write_text(ltoken)
    olddata=b'legacy plain bytes';oldhash=hashlib.sha256(olddata).hexdigest()
    oldblob=legacy/'content'/oldhash[:2]/oldhash;oldblob.parent.mkdir(parents=True);oldblob.write_bytes(olddata)
    (legacy/'snapshots').mkdir();oldid='20200101-000000-000-abcdef01'
    (legacy/'snapshots'/(oldid+'.json')).write_text(json.dumps({'id':oldid,'created':old,'entries':[{'sourceId':'a'*32,'sourcePath':str(lone),'relativePath':'legacy.txt','directory':False,'hash':oldhash,'size':len(olddata),'modified':old}],'errors':[]}))
    c2=t/'v2config.json';c2.write_text(json.dumps({'sources':[],'destination':{'volume':legacy.anchor,'relative':str(legacy.relative_to(legacy.anchor)),'token':ltoken,'selectedPath':str(legacy)},'lastSuccess':old,'lastAttempt':old,'errors':[]}))
    assert run('status',config=c2)['destinations'][0]['token']==ltoken
    rout=t/'legacy-restored';rout.mkdir();assert run('restore',ltoken,oldid,rout,config=c2)['restored']==1
    assert next(rout.rglob('legacy.txt')).read_bytes()==olddata
    c3=t/'fresh-install.json';assert run('destination',legacy,config=c3)['destinations'][0]['token']==ltoken
    # Corrupt a stored segment; original data and other drive must survive.
    for p in (store1,store2):
        h2=hashlib.sha256(b'second').hexdigest();blob=p/'content'/h2[:2]/(h2+'.pack')
        if p==store1: next(blob.iterdir()).write_bytes(b'corrupt')
    s=run('backup');assert s['destinations'][0]['errors'] and not s['destinations'][1]['errors']
    assert data.read_text()=='second'
    bad=t/'badrestore';bad.mkdir();run('restore',v1['token'],second['id'],bad,ok=False)
    # A partial snapshot does not mark a daily backup successful.
    lone.unlink();s=run('backup');assert all(d['errors'] for d in s['destinations'])
    assert any(s['errors']>0 for s in run('snapshots'))
    # Removing destination is config-only, does not erase its data.
    run('remove-destination',v1['token']);assert store1.exists() and len(run('status')['destinations'])==1
    # Large-file segmenting path (small output and only two chunks).
    huge=t/'large.txt';huge.write_bytes(b'A'*(64*1024*1024+100))
    run('add',huge);run('backup')
    hh=hashlib.sha256(huge.read_bytes()).hexdigest()
    assert len(list((store2/'content'/hh[:2]/(hh+'.pack')).glob('*')))==2
    print('PASS: two drives, offline catch-up, per-drive daily state, strong compression, segment splitting, deduplication, selected-only backup, driver snapshots, v2 migration and restore, reattach after reinstall, no overwrite and corruption isolation.')

with tempfile.TemporaryDirectory(prefix='drivevault-targets-') as td:
    t=pathlib.Path(td);cfg=t/'config.json'
    def run(*args,ok=True):
        p=subprocess.run(engine+[str(cfg)]+[str(x) for x in args],capture_output=True,text=True)
        d=json.loads(p.stdout);assert d['ok']==ok,(args,p.stdout,p.stderr)
        return d.get('result',d.get('error'))
    a=t/'drive-a';b=t/'drive-b';c=t/'drive-c'
    for p in (a,b,c):p.mkdir()
    a1=run('destination',a)['destinations'][0];b1=run('destination',b)['destinations'][1]
    allfile=t/'all.txt';allfile.write_text('all')
    single=t/'only-a.txt';single.write_text('only a')
    pair=t/'two-drives';pair.mkdir();(pair/'both.txt').write_text('both')
    run('add-targeted','all',allfile)
    s=run('add-targeted',a1['token'],single);single_id=next(x['id'] for x in s['sources'] if x['path']==str(single))
    run('add-targeted',a1['token']+','+b1['token'],pair)
    c1=run('destination',c)['destinations'][2]
    assert [d['assignedCount'] for d in run('status')['destinations']]==[3,2,1]
    run('backup')
    def files(d):
        snaps=run('snapshots');snap=next(x for x in snaps if x['destinationToken']==d['token'])
        out=pathlib.Path(tempfile.mkdtemp(prefix='restore-',dir=t))
        run('restore',d['token'],snap['id'],out)
        return {p.name:p.read_text() for p in out.rglob('*.txt')}
    assert files(a1)=={'all.txt':'all','only-a.txt':'only a','both.txt':'both'}
    assert files(b1)=={'all.txt':'all','both.txt':'both'}
    assert files(c1)=={'all.txt':'all'}
    before=run('status')['destinations']
    run('assign',b1['token'],single_id);run('backup-due')
    assert files(a1)=={'all.txt':'all','both.txt':'both'}
    assert files(b1)=={'all.txt':'all','only-a.txt':'only a','both.txt':'both'}
    assert files(c1)=={'all.txt':'all'}
    run('assign','not-a-configured-drive',single_id,ok=False)
    # Removing a destination never silently converts an explicit assignment to All.
    run('remove-destination',b1['token'])
    assert run('status')['sources'][1]['destinationTokens']==[b1['token']]
    run('backup')
    assert 'only-a.txt' not in files(a1) and 'only-a.txt' not in files(c1)
    # Reattaching that very same vault restores its assignment.
    run('destination',b1['resolved']);run('backup')
    assert files(b1)['only-a.txt']=='only a'
    print('PASS: per-file and per-folder target combinations, all includes future drives, reassignments, no leakage to unintended drives, and explicit assignments survive reattachment.')
