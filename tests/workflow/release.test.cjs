const assert = require('node:assert/strict');
const { execFileSync } = require('node:child_process');
const { mkdtempSync, readFileSync, rmSync, writeFileSync } = require('node:fs');
const { tmpdir } = require('node:os');
const { join } = require('node:path');
const { test } = require('node:test');

const tool = join(__dirname, '../../.github/release-tools/version.cjs');
const entry = '## [0.6.0] - 2026-12-14\n\n### Added\n\n- First release';

function fixture(t, changelog = entry) {
  const cwd = mkdtempSync(join(tmpdir(), 'parley-release-'));
  t.after(() => rmSync(cwd, { recursive: true, force: true }));
  const read = name => readFileSync(join(cwd, name), 'utf8');
  const write = (name, value) => writeFileSync(join(cwd, name), value);
  const exec = (command, ...args) => execFileSync(command, args, { cwd, encoding: 'utf8', stdio: 'pipe' }).trim();
  const git = (...args) => exec('git', ...args);
  write('CHANGELOGS.md', changelog);
  write('Directory.Build.props', '<Project><PropertyGroup><Version>0.0.0</Version></PropertyGroup></Project>');
  git('init', '-q');
  git('add', '.');
  git('-c', 'user.name=Test', '-c', 'user.email=test@example.com', 'commit', '-qm', 'initial');
  return { read, git, run: (mode, ref = '') => exec(process.execPath, tool, mode, ref, 'notes.md') };
}

test('start is repeatable and stable notes stop at the next release', t => {
  const { run, read } = fixture(t, '# Changelog\n\n' + entry.replaceAll('\n', '\r\n') + '\n\n## [0.5.0] - 2026-12-01\n- Old');
  assert.equal(run('start'), '0.6.0');
  assert.equal(run('start'), '0.6.0');
  assert.match(read('Directory.Build.props'), /<Version>0\.6\.0<\/Version>/);
  assert.equal(read('notes.md'), '### Added\n\n- First release\n');
  assert.equal(run('validate', 'release/0.6.0'), '0.6.0');
  assert.equal(run('stable', 'hotfix/0.6.0'), '0.6.0');
  assert.equal(run('beta', '15'), '0.6.1-beta.15');
});

test('reject mismatched props, branch, existing tags and tags on another commit', t => {
  const { run, git } = fixture(t);
  assert.throws(() => run('validate', 'release/0.6.0'), /Directory.Build.props/);
  run('start');
  assert.throws(() => run('validate', 'release/0.5.0'), /branch/);
  git('tag', '0.6.0');
  assert.throws(() => run('start'), /already exists/);
  assert.throws(() => run('validate', 'release/0.6.0'), /already exists/);
  assert.equal(run('stable', 'release/0.6.0'), '0.6.0');
  git('-c', 'user.name=Test', '-c', 'user.email=test@example.com', 'commit', '-qam', 'next');
  assert.throws(() => run('stable', 'release/0.6.0'), /already exists/);
});

test('reject invalid sections without falling through to an older version', t => {
  for (const invalid of ['', '## [0.6.0] - 2026-12-14\n### Added', entry.replace('0.6', '00.6'),
    entry.replace('12-14', '02-30'), '## broken\n' + entry, entry + '\n' + entry]) {
    const { run } = fixture(t, invalid);
    assert.throws(() => run('start'), /CHANGELOGS.md/);
  }
});
