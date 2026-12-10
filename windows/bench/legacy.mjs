import assert from 'node:assert/strict';
import { spawn, execFileSync } from 'node:child_process';
import { once } from 'node:events';
import { readFile, appendFile, rm } from 'node:fs/promises';
import { DatabaseSync } from 'node:sqlite';
import { setTimeout as delay } from 'node:timers/promises';
import path from 'node:path';
import { chromium } from 'playwright-core';

const [exe, data, stages, trial] = process.argv.slice(2);
const log = path.join(path.dirname(data), 'log', 'avvio.log');
const db = path.join(data, 'mantis.db');
const mark = (phase, now = Date.now()) => appendFile(stages, `legacy,${trial},${phase},${now}\n`);

async function poll(check, label, timeout = 60_000) {
  const end = Date.now() + timeout;
  do {
    const value = await check();
    if (value) return value;
    await delay(120);
  } while (Date.now() < end);
  throw new Error(`Timeout: ${label}`);
}

function readValue(sql) {
  const handle = new DatabaseSync(db, { readOnly: true });
  try {
    return handle.prepare(sql).get().value;
  } finally {
    handle.close();
  }
}

async function start() {
  await rm(log, { force: true });
  const began = Date.now();
  const process = spawn(exe, [], { env: { ...globalThis.process.env, MANTIS_TEST_WEBVIEW2: '1' }, stdio: 'ignore' });
  const exited = once(process, 'exit');
  try {
    const endpoint = await poll(async () => {
      if (process.exitCode !== null) throw new Error(`Launcher exited: ${process.exitCode}`);
      const contents = await readFile(log, 'utf8').catch(error => {
        if (error.code === 'ENOENT') return '';
        throw error;
      });
      const failure = contents.match(/^MANTIS_ERROR .+/m);
      if (failure) throw new Error(failure[0]);
      const url = contents.match(/^MANTIS_READY (http:\/\/127\.0\.0\.1:\d+)\/?$/m)?.[1];
      const port = contents.match(/^MANTIS_TEST_WEBVIEW2_PORT (\d+)$/m)?.[1];
      if (!url || !port) return;
      const debugUrl = `http://127.0.0.1:${port}`;
      const response = await fetch(`${debugUrl}/json/version`, { signal: AbortSignal.timeout(1000) }).catch(() => undefined);
      if (response?.ok) return { url, debugUrl };
    }, 'WebView2 ready');
    const browser = await chromium.connectOverCDP(endpoint.debugUrl, { timeout: 15000 });
    const page = await poll(() => browser.contexts()[0]?.pages()
      .find(page => page.url().startsWith(endpoint.url + '/')), 'dashboard page');
    await page.getByRole('heading', { name: 'Dashboard', exact: true }).waitFor({ timeout: 15000 });
    return { process, exited, browser, page, began, url: endpoint.url };
  } catch (error) {
    await stop({ process, exited });
    throw error;
  }
}

async function stop(instance) {
  if (!instance) return;
  await instance.browser?.close().catch(() => {});
  if (instance.process.exitCode === null) {
    execFileSync(exe, ['--exit'], { timeout: 10000, windowsHide: true });
    const finished = await Promise.race([instance.exited.then(() => true), delay(12000, false, { ref: false })]);
    if (!finished) throw new Error('Legacy launcher did not exit');
  }
}

let instance;
try {
  await mark('start');
  instance = await start();
  await mark('idle');
  await delay(3200);
  await mark('open');
  await instance.page.goto(`${instance.url}/tournaments/event?round=1`);
  await instance.page.getByRole('button', { name: 'Seleziona tavolo 2' }).waitFor();
  await delay(2400);
  await mark('result');
  await instance.page.getByRole('button', { name: 'Seleziona tavolo 2' }).click();
  await instance.page.getByRole('radio', { name: 'Vince Test Delta', exact: true }).click();
  await poll(() => readValue("SELECT result AS value FROM Match WHERE id = 'm2'") === 'P2_WIN', 'result committed');
  await delay(2400);
  await mark('standings');
  await instance.page.goto(`${instance.url}/tournaments/event?round=1&view=standings`);
  await instance.page.getByRole('cell', { name: 'Test Delta', exact: true }).waitFor();
  await delay(2400);
  await mark('closing');
  await stop(instance);
  instance = undefined;
  await mark('reopen');
  instance = await start();
  await instance.page.goto(`${instance.url}/tournaments/event?round=1`);
  await instance.page.getByRole('button', { name: 'Seleziona tavolo 2' }).waitFor();
  assert.equal(readValue("SELECT result AS value FROM Match WHERE id = 'm2'"), 'P2_WIN');
  await delay(2400);
} finally {
  await mark('end');
  await stop(instance);
}
