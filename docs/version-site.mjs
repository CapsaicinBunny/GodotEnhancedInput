import { execFileSync } from 'node:child_process';
import { cpSync, existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { basename, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const repo = fileURLToPath(new URL('../', import.meta.url));
const site = join(repo, 'docs', '_site');
const versionTag = /^v(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-((?:0|[1-9]\d*|\d*[A-Za-z-][\dA-Za-z-]*)(?:\.(?:0|[1-9]\d*|\d*[A-Za-z-][\dA-Za-z-]*))*))?$/;

function run(file, args, cwd = repo, stdio = 'inherit') {
  return execFileSync(file, args, { cwd, stdio, encoding: 'utf8' });
}

export function taggedVersion(tag) {
  const match = tag.match(versionTag);
  return match && { tag, core: match.slice(1, 4).map(BigInt), pre: match[4]?.split('.') ?? [] };
}

function compare(a, b) {
  for (let index = 0; index < a.core.length; index++) {
    if (a.core[index] !== b.core[index]) return a.core[index] > b.core[index] ? 1 : -1;
  }
  if (!a.pre.length || !b.pre.length) return Number(!a.pre.length) - Number(!b.pre.length);
  for (let index = 0; index < Math.min(a.pre.length, b.pre.length); index++) {
    const left = a.pre[index], right = b.pre[index];
    if (left === right) continue;
    const leftNumeric = /^\d+$/.test(left), rightNumeric = /^\d+$/.test(right);
    if (leftNumeric && rightNumeric) return BigInt(left) > BigInt(right) ? 1 : -1;
    if (leftNumeric !== rightNumeric) return leftNumeric ? -1 : 1;
    return left > right ? 1 : -1;
  }
  return a.pre.length - b.pre.length;
}

function pluginVersion(text) {
  return text.match(/^version\s*=\s*"([^"]+)"/m)?.[1];
}

function manifest(folder, current, versions) {
  writeFileSync(join(folder, 'versions.json'), JSON.stringify({ current, versions }, null, 2) + '\n');
}

function releaseVersions() {
  const tags = run('git', ['tag', '--list', 'v*'], repo, 'pipe').trim().split(/\r?\n/);
  return tags.map(taggedVersion).filter(Boolean).filter(({ tag }) => {
    // Earlier tags may predate the version-aware documentation pipeline.
    try {
      run('git', ['cat-file', '-e', `${tag}:docs/version-site.mjs`], repo, 'pipe');
      const cfg = run('git', ['show', `${tag}:addons/godot_enhanced_input/plugin.cfg`], repo, 'pipe');
      return pluginVersion(cfg) === tag.slice(1);
    } catch {
      return false;
    }
  }).sort((a, b) => compare(b, a));
}

// The editions the site publishes, newest first: every stable release, and the newest prerelease while
// it is newer than the newest stable release. Older prereleases are dropped: a prerelease is only worth
// reading until the next one, or the release it leads to, is out.
export function editions(versions) {
  const sorted = [...versions].sort((a, b) => compare(b, a));
  const stable = sorted.filter(item => !item.pre.length);
  const prerelease = sorted.find(item => item.pre.length);
  return prerelease && (!stable.length || compare(prerelease, stable[0]) > 0) ? [prerelease, ...stable] : stable;
}

// The edition the site root serves: the newest stable release, or the prerelease until there is one.
export function preferredEdition(shown) {
  return shown.find(item => !item.pre.length) ?? shown[0];
}

function publish() {
  const versions = editions(releaseVersions());
  if (!versions.length) throw new Error('No versioned documentation tags found.');
  const preferred = preferredEdition(versions);
  const temporary = mkdtempSync(join(tmpdir(), 'gei-docs-'));
  const assembled = join(temporary, 'site');
  mkdirSync(assembled);

  // A tag's site is the same every time it is built, so a copy built before (GEI_DOCS_CACHE/<tag>/, which the
  // Documentation workflow fills from each release's docs-site asset) is used as it is; only the others are built.
  // The tags built here are listed in docs/obj/built-tags.txt, for the workflow to store.
  const cache = process.env.GEI_DOCS_CACHE;
  const built = [];
  try {
    for (const { tag } of versions) {
      const cached = cache && join(cache, tag);
      if (cached && existsSync(join(cached, 'index.html'))) {
        console.log(`Using the stored documentation of ${tag}.`);
        cpSync(cached, join(assembled, 'versions', tag), { recursive: true });
        if (tag === preferred.tag) cpSync(cached, assembled, { recursive: true });
        continue;
      }
      const checkout = join(temporary, tag);
      run('git', ['worktree', 'add', '--detach', checkout, tag]);
      try {
        run('dotnet', ['tool', 'restore'], checkout);
        run('dotnet', ['build', 'GodotEnhancedInput.csproj', '--configuration', 'Debug',
          '--output', 'docs/obj/api-input', '-p:GenerateDocumentationFile=true', '-p:NoWarn=1591'], checkout);
        run('dotnet', ['docfx', 'metadata', 'docs/docfx.json'], checkout);
        run(process.execPath, ['docs/group-api.mjs'], checkout);
        run('dotnet', ['docfx', 'build', 'docs/docfx.json'], checkout);
        const snapshot = join(checkout, 'docs', '_site');
        readFileSync(join(snapshot, 'index.html'));
        cpSync(snapshot, join(assembled, 'versions', tag), { recursive: true });
        if (tag === preferred.tag) cpSync(snapshot, assembled, { recursive: true });
        built.push(tag);
      } finally {
        run('git', ['worktree', 'remove', '--force', checkout]);
      }
    }

    const prereleaseStatuses = new Map([['alpha', 'Alpha'], ['beta', 'Beta'], ['rc', 'RC']]);
    const choices = prefix => versions.map(({ tag, pre }) => ({
      id: tag,
      label: tag,
      status: pre.length ? prereleaseStatuses.get(pre[0].toLowerCase()) ?? 'Prerelease'
        : tag === preferred.tag ? 'Current' : 'Release',
      href: `${prefix}${tag}/`,
    }));
    manifest(assembled, preferred.tag, choices('versions/'));
    for (const { tag } of versions) manifest(join(assembled, 'versions', tag), tag, choices('../'));
    rmSync(site, { recursive: true, force: true });
    cpSync(assembled, site, { recursive: true });
    mkdirSync(join(repo, 'docs', 'obj'), { recursive: true });
    writeFileSync(join(repo, 'docs', 'obj', 'built-tags.txt'), built.map(tag => tag + '\n').join(''));
    console.log(`Published ${versions.length} documentation versions (${built.length} built, ${versions.length - built.length} stored); root serves ${preferred.tag}.`);
  } finally {
    rmSync(temporary, { recursive: true, force: true });
  }
}

// Run as a script; imported (by a test), it only provides the functions above.
if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) switch (process.argv[2]) {
  case 'preview': {
    const version = pluginVersion(readFileSync(join(repo, 'addons/godot_enhanced_input/plugin.cfg'), 'utf8'));
    const output = process.argv[3] ? resolve(process.argv[3]) : site;
    manifest(output, 'preview', [{ id: 'preview', label: version ? `v${version}` : 'Development', status: 'Preview', href: './' }]);
    break;
  }
  case 'publish':
    publish();
    break;
  default:
    throw new Error(`Usage: node ${basename(import.meta.filename)} preview [output directory] or publish`);
}
