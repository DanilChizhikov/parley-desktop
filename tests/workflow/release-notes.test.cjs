const assert = require('node:assert/strict');
const { execFileSync } = require('node:child_process');
const { createHash } = require('node:crypto');
const { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } = require('node:fs');
const { tmpdir } = require('node:os');
const { join } = require('node:path');
const { test } = require('node:test');
const tool = join(__dirname, '../../.github/release-tools/notes.cjs');
const digest = value => createHash('sha256').update(value).digest('hex');

function fixture(t, channel = 'stable') {
  const cwd = mkdtempSync(join(tmpdir(), 'desktop-notes-'));
  t.after(() => rmSync(cwd, {recursive: true, force: true}));
  const version = channel === 'stable' ? '1.2.3' : '1.2.3-beta.21';
  const assets = new Map();
  function write(name, content) { writeFileSync(join(cwd, name), content); }
  function add(dir, name, content) { write(dir + '/' + name, content); assets.set(name, digest(content)); }
  for (const [platform,suffix] of [['win','-Setup.exe'],['osx','.pkg'],['linux','.AppImage']]) {
    for (const arch of ['x64','arm64']) {
      const rid = platform + '-' + arch;
      const dir = 'dist/desktop-' + rid;
      mkdirSync(join(cwd, dir), {recursive: true});
      const name = 'Parley.Desktop-' + rid + '-' + version + '-full.nupkg';
      const content = 'package ' + rid;
      add(dir, name, content);
      add(dir, 'Parley.Desktop-' + version + '-' + rid + suffix, 'installer ' + rid);
      add(dir, 'releases.' + rid + '-' + channel + '.json', JSON.stringify({Assets:[{
        PackageId:'Parley.Desktop-' + rid, Version:version, FileName:name,
        Size:Buffer.byteLength(content), SHA256:digest(content).toUpperCase()}]}));
      if (platform === 'linux') add(dir, 'parley-desktop_' + version + '_' + (arch === 'x64' ? 'amd64':'arm64') + '.deb','deb ' + arch);
    }
  }
  if (channel === 'stable') {
    mkdirSync(join(cwd, 'dist/aur'));
    add('dist/aur','PKGBUILD','recipe');
  }
  write('changelog.md','### Fixed\n\n- Corrected behavior.\n');
  const exec = (command, ...args) => execFileSync(command,args,{cwd,encoding:'utf8',stdio:'pipe'});
  exec('git','init','-q');
  exec('git','add','changelog.md');
  exec('git','-c','user.name=Test','-c','user.email=test@example.invalid','commit','-qm','initial');
  exec('git','tag','1.2.2');
  return {cwd, assets, version, write, run: () => exec(process.execPath,tool,'Owner/Desktop',version,channel,'dist','changelog.md','notes.md'),
    notes: () => readFileSync(join(cwd,'notes.md'),'utf8')};
}

test('real staged names and SHA-256 for all six supported runtimes in stable and beta', t => {
  for (const channel of ['stable','beta']) {
    const f = fixture(t,channel);
    f.run();
    const notes = f.notes();
    assert.match(notes, /\| Platform \/ package \| x64 \| ARM64 \|/);
    for (const [name,hash] of f.assets) {
      assert.ok(notes.includes('releases/download/' + f.version + '/' + name));
      assert.ok(notes.includes(hash + '  ' + name));
    }
    assert.equal(f.assets.size, channel === 'stable' ? 21 : 20);
    assert.equal(notes.includes('PKGBUILD'),channel === 'stable');
    assert.equal(notes.includes('compare/1.2.2...1.2.3'),channel === 'stable');
    f.run();
    assert.equal(f.notes(),notes);
  }
});

test('refuse missing, extra, empty or tampered files and unsafe feed paths', t => {
  const dir = 'dist/desktop-win-x64/';
  for (const kind of ['missing','extra','empty','tampered','unsafe','duplicate']) {
    const f = fixture(t);
    const installer = dir + 'Parley.Desktop-' + f.version + '-win-x64-Setup.exe';
    const feed = dir + 'releases.win-x64-stable.json';
    if (kind === 'missing') rmSync(join(f.cwd,installer));
    if (kind === 'extra') f.write(dir + 'extra.txt','unexpected');
    if (kind === 'empty') f.write(installer,'');
    if (kind === 'tampered') f.write(dir + 'Parley.Desktop-win-x64-' + f.version + '-full.nupkg','wrong bytes');
    const json = JSON.parse(readFileSync(join(f.cwd,feed),'utf8'));
    if (kind === 'unsafe') json.Assets[0].FileName = '../bad-full.nupkg';
    if (kind === 'duplicate') json.Assets.push(json.Assets[0]);
    if (kind === 'unsafe' || kind === 'duplicate') f.write(feed,JSON.stringify(json));
    assert.throws(() => f.run(), /Invalid|Unexpected/);
  }
});

test('beta publication uses generated changelog, verifies uploaded inventory and keeps prerelease status', t => {
  const { cpSync } = require('node:fs');
  const f = fixture(t, 'beta');
  const root = join(__dirname,'../..');
  const mock = join(f.cwd,'mock');
  mkdirSync(mock);
  mkdirSync(join(f.cwd,'runner-temp'));
  mkdirSync(join(f.cwd,'published-assets'));
  cpSync(join(root,'.github'),join(f.cwd,'.github'),{recursive:true});
  const sha = execFileSync('git',['rev-parse','HEAD'],{cwd:f.cwd,encoding:'utf8'}).trim();
  const state = {isDraft:true,isPrerelease:false,name:'stale title',targetCommitish:sha,body:'old notes',assets:[]};
  f.write('state.json',JSON.stringify(state));
  writeFileSync(join(mock,'gh'), '#!/usr/bin/env node\n' + `
const fs = require('node:fs');
const path = require('node:path');
const {createHash}=require('node:crypto');
const args=process.argv.slice(2);
const state=JSON.parse(fs.readFileSync(process.env.STATE,'utf8'));
const get=key=>args[args.indexOf(key)+1];
if(args[0]==='api'){
  if(args[1].endsWith('/releases/generate-notes')){if(!args.includes('previous_tag_name=1.2.2')) process.exit(2);console.log('### Generated changes\\n- Beta fix.'); process.exit(0);}
  if(state.isDraft){console.error('(HTTP 404)');process.exit(1);}
  console.log(process.env.SHA);process.exit(0);
}
if(args[1]==='view'){console.log(JSON.stringify(state));process.exit(0);}
if(args[1]==='edit'){
  if(args.includes('--title')) state.name=get('--title');
  if(args.includes('--prerelease=true')) state.isPrerelease=true;
  if(args.includes('--prerelease=false')) state.isPrerelease=false;
  if(args.includes('--notes-file')) state.body=fs.readFileSync(get('--notes-file'),'utf8');
  if(args.includes('--draft=false')) {
    state.isDraft=false;
    state.isPrerelease=args.includes('--prerelease=true');
    state.latest=args.includes('--latest=true');
  }
}
if(args[1]==='download'){fs.copyFileSync('published-assets/'+get('--pattern'),path.join(get('--dir'),get('--pattern')));process.exit(0);}
if(args[1]==='upload') {
  state.assets=args.slice(3,args.indexOf('--clobber')).map(file=>{
    const bytes=fs.readFileSync(file);
    fs.writeFileSync('published-assets/'+path.basename(file),bytes);
    return {name:path.basename(file),size:bytes.length,digest:'sha256:'+createHash('sha256').update(bytes).digest('hex')};
  });
}
fs.writeFileSync(process.env.STATE,JSON.stringify(state));
`, {mode:0o755});
  const workflow=readFileSync(join(root,'.github/workflows/release.yml'),'utf8');
  const body=/      - name: Publish GitHub Release\n        run: \|\n([^]*?)\n        env:/.exec(workflow)[1].split('\n').map(line=>line.slice(10)).join('\n');
  const env={...process.env,PATH:mock+':'+process.env.PATH,STATE:join(f.cwd,'state.json'),SHA:sha,
    VERSION:f.version,CHANNEL:'beta',GITHUB_REPOSITORY:'Owner/Desktop',RUNNER_TEMP:join(f.cwd,'runner-temp')};
  const publish=()=>execFileSync('bash',['-e','-c',body],{cwd:f.cwd,env,encoding:'utf8',stdio:'pipe'});
  publish();
  const receipt=JSON.parse(readFileSync(env.STATE,'utf8'));
  assert.equal(receipt.isDraft,false);
  assert.equal(receipt.isPrerelease,true);
  assert.equal(receipt.latest,false);
  assert.equal(receipt.assets.length,20);
  assert.match(receipt.body,/Beta preview/);
  assert.match(receipt.body,/Generated changes/);
  assert.doesNotMatch(receipt.body,/PKGBUILD|old notes/);
  assert.equal(receipt.name,f.version);
  f.write('dist/desktop-linux-x64/parley-desktop_'+f.version+'_amd64.deb','valid rebuilt Debian package, different timestamp and bytes');
  publish();
  assert.equal(readFileSync(env.STATE,'utf8'),JSON.stringify(receipt));
  f.write('state.json',JSON.stringify({...receipt,body:receipt.body.replace('releases/download/','releases/invalid/')}));
  assert.throws(publish,/description differs/);
  f.write('state.json',JSON.stringify({...receipt,body:receipt.body.replace('Beta fix.','Incorrect fix.')}));
  assert.throws(publish,/description differs/);
  f.write('state.json',JSON.stringify({...receipt,assets:[{...receipt.assets[0],digest:'sha256:'+'0'.repeat(64)},...receipt.assets.slice(1)]}));
  assert.throws(publish,/digest differs/);
});
