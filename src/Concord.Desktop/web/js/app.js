// Placeholder page: one control per bridge message (PROTOCOL.md), everything the host answers in the log.
import { call, on, inWindow } from './bridge.js';

const $ = (id) => document.getElementById(id);
const log = (what, data) => {
  const line = `${new Date().toLocaleTimeString()} ${what}${data === undefined ? '' : ' ' + JSON.stringify(data, null, 1)}`;
  $('log').textContent = line + '\n' + $('log').textContent;
};
const ask = async (type, fields) => {
  try { const d = await call(type, fields); log(`<- ${type}`, d); return d; }
  catch (e) { log(`!! ${type} ${e.code}: ${e.message}`); return null; }
};
const args = () => $('args').value.trim().split(/\s+/).filter(Boolean);
let lastRun = null;

for (const ev of ['run.started', 'run.output', 'run.progress', 'run.waiting', 'run.exit', 'files.changed', 'settings.changed', 'drag.over', 'drag.leave', 'drop']) {
  on(ev, (d) => log(`event ${ev}`, d));
}
on('run.started', (d) => { lastRun = d.runId; });
on('drag.over', () => { $('veil').hidden = false; });
on('drag.leave', () => { $('veil').hidden = true; });
on('drop', async (d) => {
  // which drop zone is under the pointer; anywhere else on this page counts as the setup drop (DESIGN 4.1)
  const el = document.elementFromPoint(d.x, d.y);
  const zone = el && el.closest('[data-drop]');
  const target = zone ? zone.dataset.drop : 'setup';
  if (d.more > 0) log(`${d.count} items dropped: the first is used`);
  await ask('drop.route', { dropId: d.dropId, target });
});
document.addEventListener('keydown', (e) => { if (e.key === 'Escape') $('veil').hidden = true; });

const showSettings = (s) => {
  if (!s) return;
  $('internet').value = s.internet;
  $('show-commands').checked = !!s.showCommands;
  if (s.workspace) { $('instance').value = s.workspace.instance; $('profile').value = s.workspace.profile; }
};
on('settings.changed', showSettings);

$('settings-get').onclick = async () => showSettings(await ask('settings.get'));
$('internet').onchange = () => ask('settings.set', { patch: { internet: $('internet').value } });
$('show-commands').onchange = () => ask('settings.set', { patch: { showCommands: $('show-commands').checked } });
$('pick-housecarl').onclick = () => ask('settings.pickTool', { tool: 'housecarl' });
$('clear-housecarl').onclick = () => ask('settings.clearTool', { tool: 'housecarl' });
$('pick-resaver').onclick = () => ask('settings.pickTool', { tool: 'resaver' });
$('workspace-use').onclick = () => ask('workspace.use', { instance: $('instance').value, profile: $('profile').value });
$('selected-profile').onclick = () => ask('mo2.selectedProfile', $('instance').value ? { instance: $('instance').value } : {});
$('pick-folder').onclick = () => ask('pickFolder', { target: 'setup' });

const runFields = () => ({ args: args(), track: $('track').checked, allowNexusOnce: $('nexus-once').checked });
$('preview').onclick = () => ask('run.preview', runFields());
$('run').onclick = () => ask('run', runFields());
$('confirm').onclick = async () => {
  const c = await ask('confirm.request', { args: args() });
  // the real page shows the change here and runs only on the user's click; this check page runs at once
  if (c) await ask('run', { ...runFields(), token: c.token });
};
$('stop').onclick = () => lastRun ? ask('stop', { runId: lastRun }) : log('nothing started yet');
$('current').onclick = () => ask('runs.current');
$('run-help').onclick = () => ask('run', { args: ['help'] });
$('run-version').onclick = () => ask('run', { args: ['--version'] });
$('run-refused').onclick = () => ask('run', { args: ['saves', 'clean', 'Save 1'] });

$('list').onclick = () => ask('list', { path: $('path').value });
$('read').onclick = () => ask('read', { path: $('path').value });
$('open-path').onclick = () => ask('openPath', { path: $('path').value });
$('read-outside').onclick = () => ask('read', { path: '..\\..\\x.txt' });
$('link-ok').onclick = () => ask('openExternal', { url: 'https://www.nexusmods.com/skyrimspecialedition/mods/204041' });
$('link-bad').onclick = () => ask('openExternal', { url: 'https://example.com/' });
$('clear').onclick = () => { $('log').textContent = ''; };

if (!inWindow) $('hello').textContent = 'Open this page inside Concord Desktop: the bridge is not here.';
else {
  const h = await ask('hello');
  if (h) {
    $('hello').textContent = `protocol ${h.protocol}, window ${h.app}, concord ${h.concord.version || '(version unknown)'}; ` +
      `capabilities: ${h.capabilities.length ? h.capabilities.join(', ') : 'none yet'}`;
    showSettings(h.settings);
  }
}
