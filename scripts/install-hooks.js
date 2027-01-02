// Installs this repo's Claude Code hooks into a shared folder (default ~/.claude/hooks) and registers them in the user's settings.json.
// Usage: node scripts/install-hooks.js <status|install|remove> [--settings <file>] [--hooks-dir <dir>]
// Runs from any clone, and from the shared copy it installs (which can then manage itself). Hooks are matched by file name, not by the
// clone's path, so no clone replaces another's entry. remove unregisters the hooks and keeps the copies.
// Prints one JSON object: { settings, hooks: [{ name, event, installed }] } (install adds "copied"), or { error }. Writes a .bak copy first.
const fs = require('fs');
const os = require('os');
const path = require('path');

const HOOKS = [
  { name: 'worktree-check', event: 'UserPromptSubmit', file: 'worktree-check.js' },
  { name: 'plan-intercept', event: 'UserPromptSubmit', file: 'plan-intercept.js' },
  { name: 'no-continue-question', event: 'Stop', file: 'no-continue-question.js' },
];

// The shared copy holds the hooks plus this installer.
const SHARED_FILES = [...HOOKS.map((hook) => hook.file), 'install-hooks.js'];

function commandFor(hooksDir, hook) {
  return `node "${path.join(hooksDir, hook.file).replace(/\\/g, '/')}"`;
}

// An entry belongs to a hook when its command runs that file name from some hooks folder.
function isOwned(command, file) {
  return typeof command === 'string' && command.replace(/\\/g, '/').replace(/"/g, '').endsWith(`/${file}`);
}

function installed(settings, hook) {
  const groups = settings.hooks?.[hook.event] ?? [];
  return groups.some((group) => (group.hooks ?? []).some((h) => isOwned(h.command, hook.file)));
}

// Drops this hook's commands from the groups; a group left empty is dropped too, other groups stay as they are.
function removeOwned(groups, file) {
  const kept = [];
  for (const group of groups) {
    const hooks = group.hooks ?? [];
    const rest = hooks.filter((h) => !isOwned(h.command, file));
    if (rest.length === hooks.length) {
      kept.push(group);
    } else if (rest.length > 0) {
      kept.push({ ...group, hooks: rest });
    }
  }
  return kept;
}

// Pure: returns new settings with this hook registered at command. Re-running is a no-op; an entry from another folder is replaced.
function withHook(settings, command, hook) {
  const next = structuredClone(settings);
  next.hooks ??= {};
  const groups = removeOwned(next.hooks[hook.event] ?? [], hook.file);
  groups.push({ hooks: [{ type: 'command', command }] });
  next.hooks[hook.event] = groups;
  return next;
}

// Pure: returns new settings without this hook; an event or hooks key left empty is removed.
function withoutHook(settings, hook) {
  const next = structuredClone(settings);
  if (!next.hooks) {
    return next;
  }
  const groups = removeOwned(next.hooks[hook.event] ?? [], hook.file);
  if (groups.length > 0) {
    next.hooks[hook.event] = groups;
  } else {
    delete next.hooks[hook.event];
  }
  if (Object.keys(next.hooks).length === 0) {
    delete next.hooks;
  }
  return next;
}

// Copies each file from the first source folder that has it. Returns the names whose content changed; a file already in place is left alone.
function copyHooks(sourceDirs, targetDir, files) {
  const changed = [];
  fs.mkdirSync(targetDir, { recursive: true });
  for (const file of files) {
    const source = sourceDirs.map((dir) => path.join(dir, file)).find((p) => fs.existsSync(p));
    if (!source) {
      continue;
    }
    const target = path.join(targetDir, file);
    if (path.resolve(source) === path.resolve(target)) {
      continue;
    }
    const content = fs.readFileSync(source);
    if (fs.existsSync(target) && fs.readFileSync(target).equals(content)) {
      continue;
    }
    fs.writeFileSync(target, content);
    changed.push(file);
  }
  return changed;
}

function readSettings(file) {
  if (!fs.existsSync(file)) {
    return {};
  }
  return JSON.parse(fs.readFileSync(file, 'utf8'));
}

function status(settings, file) {
  return { settings: file, hooks: HOOKS.map((hook) => ({ name: hook.name, event: hook.event, installed: installed(settings, hook) })) };
}

function main(argv) {
  const [action = 'status', ...rest] = argv;
  if (action !== 'status' && action !== 'install' && action !== 'remove') {
    throw new Error(`unknown action: ${action}`);
  }
  const option = (name, fallback) => {
    const at = rest.indexOf(name);
    return at >= 0 ? rest[at + 1] : fallback;
  };
  const home = path.join(os.homedir(), '.claude');
  const file = option('--settings', path.join(home, 'settings.json'));
  const hooksDir = option('--hooks-dir', path.join(home, 'hooks'));
  const current = readSettings(file);
  if (action === 'status') {
    return status(current, file);
  }

  let copied = [];
  if (action === 'install') {
    copied = copyHooks([__dirname, path.join(__dirname, '..', '.claude', 'hooks')], hooksDir, SHARED_FILES);
    for (const hook of HOOKS) {
      if (!fs.existsSync(path.join(hooksDir, hook.file))) {
        throw new Error(`hook file missing: ${path.join(hooksDir, hook.file)}`);
      }
    }
  }
  const next = action === 'install'
    ? HOOKS.reduce((s, hook) => withHook(s, commandFor(hooksDir, hook), hook), current)
    : HOOKS.reduce((s, hook) => withoutHook(s, hook), current);
  if (JSON.stringify(next) !== JSON.stringify(current)) {
    if (fs.existsSync(file)) {
      fs.copyFileSync(file, `${file}.bak`);
    }
    fs.mkdirSync(path.dirname(file), { recursive: true });
    fs.writeFileSync(file, `${JSON.stringify(next, null, 2)}\n`);
  }
  return { ...status(next, file), ...(action === 'install' ? { copied } : {}) };
}

module.exports = { HOOKS, SHARED_FILES, commandFor, installed, withHook, withoutHook, copyHooks };

if (require.main === module) {
  try {
    process.stdout.write(`${JSON.stringify(main(process.argv.slice(2)))}\n`);
  } catch (error) {
    process.stdout.write(`${JSON.stringify({ error: error.message })}\n`);
    process.exitCode = 1;
  }
}