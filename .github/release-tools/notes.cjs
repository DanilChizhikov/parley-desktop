const { execFileSync } = require('node:child_process');
const { createHash } = require('node:crypto');
const { createReadStream, lstatSync, readFileSync, readdirSync, writeFileSync } = require('node:fs');
const { join } = require('node:path');

const stablePattern = /^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$/;
const betaPattern = /^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)-beta\.[1-9]\d*$/;
const platforms = [
  ['win', 'Windows installer', '-Setup.exe'],
  ['osx', 'macOS installer', '.pkg'],
  ['linux', 'Linux AppImage', '.AppImage'],
];

async function hash(path) {
  const digest = createHash('sha256');
  for await (const data of createReadStream(path)) digest.update(data);
  return digest.digest('hex');
}

function previousStable(version) {
  if (!stablePattern.test(version) && !betaPattern.test(version)) throw new Error('Invalid release version.');
  const parts = version.split('-')[0].split('.').map(BigInt);
  return execFileSync('git', ['tag', '--merged', 'HEAD', '--sort=-version:refname'], {encoding: 'utf8'}).trim().split('\n')
    .find(tag => stablePattern.test(tag) && tag.split('.').map(BigInt).some((part, i, other) =>
      part < parts[i] && other.slice(0, i).every((value, j) => value === parts[j])));
}

async function render(repository, version, channel, dist, changelogPath, outputPath) {
  if (!/^[A-Za-z0-9_.-]+\/[A-Za-z0-9_.-]+$/.test(repository) ||
      !((channel === 'stable' && stablePattern.test(version)) || (channel === 'beta' && betaPattern.test(version)))) {
    throw new Error('Invalid release repository, version or channel.');
  }
  const notes = readFileSync(changelogPath, 'utf8').trim();
  if (!notes) throw new Error('Missing release notes.');
  const base = 'https://github.com/' + repository;
  const assets = new Map();
  const link = (name, title = name) => '[' + title + '](' + base + '/releases/download/' + version + '/' + name + ')';
  async function register(dir, names) {
    if (names.length !== new Set(names).size ||
        readdirSync(dir).sort().join('\n') !== names.toSorted().join('\n')) {
      throw new Error('Unexpected or missing staged files in ' + dir);
    }
    for (const name of names) {
      if (!/^[A-Za-z0-9._-]+$/.test(name) || assets.has(name)) throw new Error('Invalid or duplicate asset name: ' + name);
      const path = join(dir, name);
      const stat = lstatSync(path);
      if (!stat.isFile() || stat.size === 0) throw new Error('Invalid staged asset ' + path);
      assets.set(name, {size: stat.size, hash: await hash(path)});
    }
  }
  const rows = [];
  const updaterRows = [];
  const debs = [];
  for (const [platform, title, suffix] of platforms) {
    const installers = [];
    for (const architecture of ['x64', 'arm64']) {
      const rid = platform + '-' + architecture;
      const dir = join(dist, 'desktop-' + rid);
      const installer = 'Parley.Desktop-' + version + '-' + rid + suffix;
      const feed = 'releases.' + rid + '-' + channel + '.json';
      const json = JSON.parse(readFileSync(join(dir, feed), 'utf8'));
      const entry = json.Assets?.[0];
      if (json.Assets?.length !== 1 || entry.PackageId !== 'Parley.Desktop-' + rid || entry.Version !== version ||
          !/^[A-Za-z0-9._-]+-full\.nupkg$/.test(entry.FileName)) {
        throw new Error('Invalid update feed: ' + feed);
      }
      const names = [installer, feed, entry.FileName];
      if (platform === 'linux') {
        const deb = 'parley-desktop_' + version + '_' + (architecture === 'x64' ? 'amd64' : 'arm64') + '.deb';
        names.push(deb);
        debs.push(link(deb, '.deb'));
      }
      await register(dir, names);
      const pkg = assets.get(entry.FileName);
      if (pkg.size !== entry.Size || pkg.hash !== entry.SHA256?.toLowerCase()) {
        throw new Error('Invalid update package contents: ' + entry.FileName);
      }
      installers.push(link(installer, suffix === '-Setup.exe' ? 'Setup.exe' : suffix));
      updaterRows.push('| ' + rid + ' | ' + link(feed, 'Feed') + ' | ' + link(entry.FileName, 'Full package') + ' |');
    }
    rows.push('| ' + title + ' | ' + installers.join(' | ') + ' |');
  }
  rows.push('| Linux Debian package | ' + debs.join(' | ') + ' |');
  if (channel === 'stable') {
    const recipe = join(dist, 'aur', 'PKGBUILD');
    const stat = lstatSync(recipe);
    if (!stat.isFile() || stat.size === 0 || assets.has('PKGBUILD')) throw new Error('Invalid PKGBUILD.');
    assets.set('PKGBUILD', {size: stat.size, hash: await hash(recipe)});
    rows.push('| Arch Linux | ' + link('PKGBUILD') + ' | ' + link('PKGBUILD') + ' |');
  }
  const body = [
    '## ' + (channel === 'stable' ? 'Stable' : 'Beta preview') + ' · Parley Desktop ' + version,
    '',
    'Desktop workspace for coding agents. Installers include the .NET runtime.',
    '',
    '## Download',
    '',
    '| Platform / package | x64 | ARM64 |',
    '| --- | --- | --- |',
    ...rows,
    '',
    'Windows and macOS installers are unsigned; macOS packages are also unnotarized. See the [installation guide](' + base + '/tree/' + version + '#installation).',
    '',
    '<details>',
    '<summary>Update service files (not manual installers)</summary>',
    '',
    '| Runtime | Update feed | Full update package |',
    '| --- | --- | --- |',
    ...updaterRows,
    '',
    '</details>',
    '',
    '## SHA-256',
    '',
    '```text',
    ...[...assets].sort(([a], [b]) => a < b ? -1 : a > b ? 1 : 0).map(([name, file]) => file.hash + '  ' + name),
    '```',
    '',
    '## Changelog',
    '',
    notes,
  ];
  if (channel === 'stable') {
    const previous = previousStable(version);
    if (previous) body.push('', '**Full comparison:** [' + previous + '...' + version + '](' + base + '/compare/' + previous + '...' + version + ')');
  }
  writeFileSync(outputPath, body.join('\n') + '\n');
}

if (process.argv[2] === 'previous-stable') {
  console.log(previousStable(process.argv[3]) ?? '');
} else {
  render(...process.argv.slice(2)).catch(error => { console.error(error.message); process.exitCode = 1; });
}
