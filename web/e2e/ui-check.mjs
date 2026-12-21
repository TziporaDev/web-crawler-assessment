// End-to-end check of the React UI: it opens the real app in a headless Chrome and clicks through
// Start Crawl, Job Details (progress and tree), History and the error states.
//
// Run it while the whole system is up:
//   docker compose up -d --build --wait
//   node web/e2e/ui-check.mjs
//
// Needs Node 22 or newer (built-in fetch and WebSocket) and Google Chrome or Chromium. No npm install.
// The check crawls a real site, so the worker needs internet access. Settings, all optional:
//   E2E_BASE_URL            the UI                              (default http://localhost:3000)
//   E2E_CRAWL_URL           the site to crawl, with depth 1     (default https://www.iana.org/)
//   E2E_CRAWL_TIMEOUT       seconds to wait for the crawl       (default 120)
//   E2E_SCREENSHOT_DIR      save a screenshot of every screen in this folder
//   CHROME_PATH             the browser to use                  (default: the usual install places)
//
// Tested on Windows with Chrome. The exit code is 0 when every step passed, otherwise 1.
import { spawn, spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

const BASE_URL = (process.env.E2E_BASE_URL ?? 'http://localhost:3000').replace(/\/$/, '');
const CRAWL_URL = process.env.E2E_CRAWL_URL ?? 'https://www.iana.org/';
const CRAWL_TIMEOUT_MS = Number(process.env.E2E_CRAWL_TIMEOUT ?? 120) * 1000;
const SCREENSHOT_DIR = process.env.E2E_SCREENSHOT_DIR;

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

function findBrowser() {
  const candidates = [
    process.env.CHROME_PATH,
    'C:/Program Files/Google/Chrome/Application/chrome.exe',
    'C:/Program Files (x86)/Google/Chrome/Application/chrome.exe',
    '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
    '/usr/bin/google-chrome',
    '/usr/bin/google-chrome-stable',
    '/usr/bin/chromium',
    '/usr/bin/chromium-browser',
  ];
  return candidates.find((path) => path && existsSync(path));
}

// ---- the browser: started here with its own empty profile, and always stopped at the end ----

let browser;
let profileDir;

async function startBrowser() {
  const path = findBrowser();
  if (!path) throw new Error('Chrome was not found. Set CHROME_PATH to the browser program.');
  profileDir = mkdtempSync(join(tmpdir(), 'crawler-e2e-'));
  browser = spawn(path, [
    '--headless=new',
    '--remote-debugging-port=0', // a free port; Chrome writes it to DevToolsActivePort in the profile
    `--user-data-dir=${profileDir}`,
    '--no-first-run',
    '--no-default-browser-check',
    'about:blank',
  ], { stdio: 'ignore' });

  const portFile = join(profileDir, 'DevToolsActivePort');
  for (let i = 0; i < 100 && !existsSync(portFile); i++) await sleep(150);
  if (!existsSync(portFile)) throw new Error('Chrome did not start.');
  return readFileSync(portFile, 'utf8').split('\n')[0];
}

function stopBrowser() {
  if (browser?.pid) {
    // On Windows the browser has child processes: stop the whole tree.
    if (process.platform === 'win32') spawnSync('taskkill', ['/PID', String(browser.pid), '/T', '/F'], { stdio: 'ignore' });
    else browser.kill();
  }
  if (profileDir) {
    try {
      rmSync(profileDir, { recursive: true, force: true, maxRetries: 10, retryDelay: 300 });
    } catch { /* a temporary folder; the system removes it later */ }
  }
}

// ---- a minimal DevTools protocol client ----

let ws;
let nextId = 0;
const pending = new Map();
const browserErrors = [];

async function connect(port) {
  let page;
  for (let i = 0; i < 50 && !page; i++) {
    try {
      page = (await (await fetch(`http://127.0.0.1:${port}/json`)).json()).find((target) => target.type === 'page');
    } catch { /* the browser is still starting */ }
    if (!page) await sleep(200);
  }
  if (!page) throw new Error('No browser page to control.');

  ws = new WebSocket(page.webSocketDebuggerUrl);
  await new Promise((resolve, reject) => {
    ws.addEventListener('open', resolve);
    ws.addEventListener('error', () => reject(new Error('Cannot connect to the browser.')));
  });
  ws.addEventListener('message', (event) => {
    const message = JSON.parse(event.data);
    if (message.id && pending.has(message.id)) {
      pending.get(message.id)(message);
      pending.delete(message.id);
    } else if (message.method === 'Runtime.exceptionThrown') {
      const details = message.params.exceptionDetails;
      browserErrors.push(details.exception?.description ?? details.text);
    } else if (message.method === 'Runtime.consoleAPICalled' && message.params.type === 'error') {
      browserErrors.push(message.params.args.map((arg) => arg.value ?? arg.description).join(' '));
    }
  });
}

const send = (method, params = {}) => new Promise((resolve, reject) => {
  const id = ++nextId;
  pending.set(id, (m) => (m.error ? reject(new Error(`${method}: ${m.error.message}`)) : resolve(m.result)));
  ws.send(JSON.stringify({ id, method, params }));
});

async function js(expression) {
  const result = await send('Runtime.evaluate', { expression, returnByValue: true, awaitPromise: true });
  if (result.exceptionDetails) {
    throw new Error(result.exceptionDetails.exception?.description ?? result.exceptionDetails.text);
  }
  return result.result.value;
}

async function waitFor(expression, what, timeoutMs = 20000) {
  const end = Date.now() + timeoutMs;
  while (Date.now() < end) {
    try {
      const value = await js(expression);
      if (value) return value;
    } catch { /* the page is still loading */ }
    await sleep(250);
  }
  throw new Error(`Timed out waiting for ${what}`);
}

// ---- what a user does ----

const quote = JSON.stringify;
const click = (selector) => js(`document.querySelector(${quote(selector)}).click()`);
const text = (selector) => js(`document.querySelector(${quote(selector)})?.innerText ?? null`);

// Focus, select the old text and insert the new text: the same events that React listens to when a user types.
async function type(selector, value) {
  await js(`(() => { const el = document.querySelector(${quote(selector)}); el.focus(); el.select(); })()`);
  await send('Input.insertText', { text: value });
}

async function open(path, readyExpression, what) {
  await send('Page.navigate', { url: `${BASE_URL}${path}` });
  await waitFor(readyExpression, what);
}

async function screenshot(name) {
  if (!SCREENSHOT_DIR) return;
  mkdirSync(SCREENSHOT_DIR, { recursive: true });
  const { data } = await send('Page.captureScreenshot', { format: 'png' });
  writeFileSync(join(SCREENSHOT_DIR, `${name}.png`), Buffer.from(data, 'base64'));
}

const pass = (name, detail = '') => console.log(`PASS ${name}${detail ? ` -> ${detail}` : ''}`);

function expect(condition, message) {
  if (!condition) throw new Error(message);
}

const isFinished = (status) => status === 'Completed' || status === 'Failed';

// ---- the check ----

async function check() {
  await connect(await startBrowser());
  await send('Page.enable');
  await send('Runtime.enable');
  await send('Emulation.setDeviceMetricsOverride', { width: 1100, height: 800, deviceScaleFactor: 1, mobile: false });

  // 1. Start Crawl screen
  await open('/', '!!document.querySelector("form")', 'the Start Crawl form');
  pass('Start Crawl screen renders', await text('h1'));

  // 2. Error state: the API rejects a private address and the UI shows its message
  await type('input[type=url]', 'http://localhost');
  await click('button[type=submit]');
  const apiError = await waitFor('document.querySelector("[role=alert]")?.innerText', 'the API error message');
  expect(/localhost/.test(apiError), `unexpected error text: ${apiError}`);
  expect(await js('!document.querySelector("button[type=submit]").disabled'), 'the button stays disabled after an error');
  pass('API error is shown and the button works again', apiError);

  // The old message must not stay on screen when the user edits the form.
  await type('input[type=url]', 'https://example.com');
  expect(await js('!document.querySelector("[role=alert]")'), 'the error is still shown after the user edited the URL');
  await type('input[type=url]', 'http://localhost'); // the same invalid URL: the same error, then the depth is edited
  await click('button[type=submit]');
  await waitFor('!!document.querySelector("[role=alert]")', 'the API error message, second time');
  await type('input[type=number]', '2');
  expect(await js('!document.querySelector("[role=alert]")'), 'the error is still shown after the user edited the depth');
  pass('The error disappears when the URL or the depth is edited');

  // 3. A real crawl, depth 1 to keep it short
  await type('input[type=url]', CRAWL_URL);
  await type('input[type=number]', '1');
  await click('button[type=submit]');
  await waitFor('location.pathname.startsWith("/jobs/")', 'navigation to Job Details');
  const jobId = await js('location.pathname.split("/")[2]');
  pass('Submit opens Job Details', `/jobs/${jobId}`);

  // 4. The status and the number of pages change while the job runs (polling)
  const progress = [];
  let status = '';
  const crawlEnd = Date.now() + CRAWL_TIMEOUT_MS;
  while (!isFinished(status) && Date.now() < crawlEnd) {
    status = (await text('.badge')) ?? '';
    const pages = ((await text('main p strong')) ?? '').replace('Pages crawled: ', '');
    const point = status ? `${status}(${pages})` : null;
    if (point && progress.at(-1) !== point) progress.push(point);
    if (!isFinished(status)) await sleep(400);
  }
  expect(status === 'Completed', `the job ended as "${status || 'not finished'}": ${progress.join(' > ')}`);
  pass('Progress is updated until the job is finished', progress.join(' > '));

  // 5. The tree of the finished job
  await waitFor('!!document.querySelector("ul.tree li")', 'the tree');
  const rootRow = (await text('ul.tree .tree-row')).replace(/\s+/g, ' ');
  expect(/ratio: \d\.\d\d · outgoing links: \d+/.test(rootRow), `the root has no ratio and links: ${rootRow}`);
  pass('Tree is shown, the start page has a ratio and links', rootRow);
  pass('Job details', (await text('dl')).replace(/\n/g, ' | '));

  const closedBranch = 'ul.tree .toggle[aria-expanded=false]';
  if (await js(`!!document.querySelector(${quote(closedBranch)})`)) {
    const before = await js('document.querySelectorAll("ul.tree li").length');
    await click(closedBranch);
    const after = await js('document.querySelectorAll("ul.tree li").length');
    expect(after > before, `expanding a branch did not show more pages (${before} -> ${after})`);
    pass('A branch can be expanded', `${before} -> ${after} visible pages`);
  }
  await screenshot('job-details');

  // 6. History: through the menu, find the new job, open it
  await click('nav a[href="/jobs"]');
  await waitFor('!!document.querySelector("table")', 'the History table');
  const newest = (await text('tbody tr')).replace(/\s+/g, ' ');
  expect(newest.includes(CRAWL_URL) && newest.includes('Completed'), `the newest history row is "${newest}"`);
  await screenshot('history');
  await click('tbody tr a');
  await waitFor(`location.pathname === "/jobs/${jobId}" && !!document.querySelector("dl")`, 'Job Details from History');
  pass('History lists the newest job first and opens it', newest);

  // 7. A reload on a deep link: the web server must return the app, not a 404
  await open(`/jobs/${jobId}`, '!!document.querySelector("dl")', 'Job Details after a reload');
  pass('A deep link works after a reload');

  // 8. Error states of Job Details
  await open('/jobs/11111111-1111-1111-1111-111111111111', '!!document.querySelector("[role=alert]")', 'the unknown job error');
  pass('Unknown job shows the API message', await text('[role=alert]'));
  await open('/jobs/not-a-guid', '!!document.querySelector("[role=alert]")', 'the invalid id error');
  pass('Invalid id shows the API message', await text('[role=alert]'));

  expect(browserErrors.length === 0, `errors in the browser console: ${browserErrors.join(' / ')}`);
  pass('No errors in the browser console');
}

let failed = false;
try {
  await check();
} catch (error) {
  console.error(`FAIL ${error.message}`);
  failed = true;
} finally {
  ws?.close();
  stopBrowser();
}
console.log(failed ? 'End-to-end check FAILED' : 'End-to-end check passed');
process.exit(failed ? 1 : 0);
