const { execFileSync } = require('node:child_process');
const { readFileSync, writeFileSync } = require('node:fs');

function readRelease() {
  const changelog = readFileSync('CHANGELOGS.md', 'utf8').replaceAll('\r\n', '\n');
  const sections = changelog.split(/^##[ \t]+/m).slice(1);
  const versions = new Set();
  let release;
  for (const section of sections) {
    const [heading, ...lines] = section.split('\n');
    const match = /^\[((?:0|[1-9]\d*)(?:\.(?:0|[1-9]\d*)){2})\] - (\d{4}-\d{2}-\d{2})$/.exec(heading.trimEnd());
    if (!match || !Number.isFinite(Date.parse(match[2])) || new Date(match[2]).toISOString().slice(0, 10) !== match[2]) {
      throw new Error('CHANGELOGS.md requires ## [X.Y.Z] - YYYY-MM-DD headings.');
    }
    const version = match[1];
    if (versions.has(version)) throw new Error('Duplicate version in CHANGELOGS.md: ' + version);
    versions.add(version);
    release ??= { version, notes: lines.join('\n').trim() };
  }
  if (!release || !release.notes.split('\n').some(line => line.trim() && !line.trim().startsWith('#'))) {
    throw new Error('Missing release notes in CHANGELOGS.md.');
  }
  return release;
}

function git(...args) {
  return execFileSync('git', args, { encoding: 'utf8' }).trim();
}

function resolveVersion(mode, ref, notesPath) {
  const { version, notes } = readRelease();
  if (mode === 'beta') {
    const [major, minor, patch] = version.split('.');
    if (!/^[1-9]\d*$/.test(ref)) throw new Error('Expected a workflow run number.');
    return major + '.' + minor + '.' + (Number(patch) + 1) + '-beta.' + ref;
  }
  if (mode !== 'start' && mode !== 'validate' && mode !== 'stable') throw new Error('Invalid release mode.');
  if (mode !== 'start' && ref !== 'release/' + version && ref !== 'hotfix/' + version) {
    throw new Error('Release branch must match CHANGELOGS.md version ' + version);
  }
  if (git('tag', '--list', version) &&
      (mode !== 'stable' || git('rev-parse', 'refs/tags/' + version + '^{commit}') !== git('rev-parse', 'HEAD'))) {
    throw new Error('Tag ' + version + ' already exists.');
  }
  const path = 'Directory.Build.props';
  const props = readFileSync(path, 'utf8');
  const tags = props.match(/<Version>[^<]*<\/Version>/g);
  const expected = '<Version>' + version + '</Version>';
  if (tags?.length !== 1 || (mode !== 'start' && tags[0] !== expected)) {
    throw new Error('Expected one matching Version in Directory.Build.props.');
  }
  if (mode === 'start') writeFileSync(path, props.replace(tags[0], expected));
  if (notesPath) writeFileSync(notesPath, notes + '\n');
  return version;
}

console.log(resolveVersion(...process.argv.slice(2)));
