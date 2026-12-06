import { readFileSync } from 'node:fs';

const lock = JSON.parse(readFileSync(process.argv[2], 'utf8'));
if (lock.lockfileVersion !== 3 || !lock.packages?.['']) {
  throw new Error('Expected an npm v3 package lock');
}

for (const [name, entry] of Object.entries(lock.packages)) {
  if (name === '') continue;

  const url = new URL(entry.resolved);
  if (
    entry.link ||
    url.origin !== 'https://registry.npmjs.org' ||
    url.username || url.password || url.search || url.hash ||
    !url.pathname.endsWith('.tgz') ||
    !/^sha512-[A-Za-z0-9+/]{86}==$/.test(entry.integrity ?? '')
  ) {
    throw new Error(`Unapproved npm artifact in lockfile at ${name}`);
  }
}
