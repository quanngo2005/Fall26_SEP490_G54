// DSL -> PlantUML in the G54 sample style (autonumber, activation bars, Service -> Repository -> Database and back).
const fs = require('fs');
const [src, out] = process.argv.slice(2);
if (!src || !out) {
  console.error('Usage: node gen.js <input.dsl> <output.puml>');
  process.exit(2);
}
const lines = fs.readFileSync(src, 'utf8').split(/\r?\n/);

const meta = { title: '', actor: 'User', ctrl: 'Controller', svc: 'Service', with: [] };
const body = [];
const P = {
  Perm: 'participant ":IPermissionService" as Perm',
  Dept: 'participant ":DepartmentService" as Dept',
  Log: 'participant ":TargetChangeLogService" as Log',
  Notif: 'participant ":INotifier" as Notif',
  Def: 'participant ":BranchYearTargetImportDefinition" as Def',
  Commit: 'participant ":BranchYearTargetCommitter" as Commit',
};

let cur = 'Svc';
const read = (ind, call, sel, ents, ret) => [
  `${ind}${cur} -> Repo : ${call}`, `${ind}activate Repo`,
  `${ind}Repo -> DB : ${sel}`, `${ind}DB --> Repo : ${ents}`,
  `${ind}Repo --> ${cur} : ${ret}`, `${ind}deactivate Repo`,
];
const err = (ind, exc, status) => [
  ...(cur === 'Svc' ? [] : [`${ind}${cur} --> Svc : ${exc}`]),
  `${ind}Svc --> Ctrl : ${exc}`, `${ind}Ctrl --> UI : ${status}`, `${ind}UI --> User : Show error`,
];
const side = (ind, who, call, sel, ent) => [
  `${ind}Svc -> ${who} : ${call}`, `${ind}activate ${who}`,
  `${ind}${who} -> DB : ${sel}`, `${ind}DB --> ${who} : ${ent}`,
  `${ind}${who} --> Svc : void`, `${ind}deactivate ${who}`,
];

for (const raw of lines) {
  const ind = (raw.match(/^\s*/) || [''])[0];
  const l = raw.trim();
  let m;
  if (!l) { body.push(''); continue; }
  if ((m = l.match(/^@(\w+) (.*)$/))) {
    if (m[1] === 'with') meta.with = m[2].trim().split(/\s+/).filter(Boolean);
    else meta[m[1]] = m[2].trim();
    continue;
  }
  if ((m = l.match(/^R (.*?) ; (.*?) ; (.*?) ; (.*)$/))) { body.push(...read(ind, m[1], m[2], m[3], m[4])); continue; }
  if ((m = l.match(/^W (.*?) ; (.*)$/))) {
    body.push(`${ind}Svc -> Repo : ${m[1]}`, `${ind}activate Repo`, `${ind}Repo --> Svc : ${m[2]}`, `${ind}deactivate Repo`); continue;
  }
  if ((m = l.match(/^ERRALT (.*?) ; (.*?) ; (.*)$/))) {
    body.push(`${ind}alt ${m[1]}`, ...err(ind + '  ', m[2], m[3]), `${ind}end`); continue;
  }
  if ((m = l.match(/^SAVE ; (.*)$/))) {
    body.push(`${ind}Svc -> Repo : SaveChangesAsync`, `${ind}activate Repo`,
      `${ind}Repo -> DB : INSERT / UPDATE ${m[1]}`, `${ind}DB --> Repo : ${m[1]}`,
      `${ind}Repo --> Svc : saved`, `${ind}deactivate Repo`); continue;
  }
  if (l === 'TXBEGIN') {
    body.push(`${ind}Svc -> Repo : ExecuteInTransactionAsync`, `${ind}activate Repo`, `${ind}Repo -> DB : BEGIN`); continue;
  }
  if ((m = l.match(/^TXEND ; (.*)$/))) {
    body.push(`${ind}Repo -> DB : flush tracked changes + COMMIT`, `${ind}DB --> Repo : ${m[1]}`,
      `${ind}Repo --> Svc : committed`, `${ind}deactivate Repo`); continue;
  }
  if ((m = l.match(/^LOG (.*)$/))) { body.push(...side(ind, 'Log', m[1], 'INSERT TargetChangeLog', 'TargetChangeLog')); continue; }
  if ((m = l.match(/^NOTIFY (.*)$/))) { body.push(...side(ind, 'Notif', m[1], 'INSERT Notification', 'Notification')); continue; }
  if ((m = l.match(/^AS (\w+)$/))) { cur = m[1]; continue; }
  if (l === 'ACCESS') {
    body.push(
      `${ind}ref over ${cur}, Perm, Repo : DepartmentAccessGuard.EnsureDepartmentAccessAsync(userId, departmentId)\\nsee diagram "Department Access Check"`,
      `${ind}alt department outside caller scope`,
      ...err(ind + '  ', 'ForbiddenException', '403 Forbidden'), `${ind}end`);
    continue;
  }
  body.push(raw);
}

const usesParticipant = (k) =>
  meta.with.includes(k) ||
  body.some((b) => new RegExp(`(^|\\s|,)(?:${k})(?=\\s*(?:->|-->|<-|<--|:|,|\\s|$))`).test(b.replace(/:.*$/, '')));
const parts = ['Perm', 'Dept', 'Log', 'Notif', 'Def', 'Commit'].filter(usesParticipant);
const head = [
  '@startuml', `title ${meta.title}`,
  'skinparam shadowing false', 'skinparam defaultFontName "Segoe UI"', 'skinparam defaultFontSize 12',
  'skinparam sequenceMessageAlign left', 'skinparam maxMessageSize 170',
  'skinparam ParticipantBackgroundColor #E8E8F5',
  'skinparam ParticipantBorderColor #CCCCCC', 'skinparam SequenceLifeLineBorderColor #AAAAAA', 'skinparam ArrowColor #222222',
  'autonumber',
  `actor "${meta.actor}" as User`, 'participant FrontendUI as UI',
  `participant ":${meta.ctrl}" as Ctrl`, `participant ":${meta.svc}" as Svc`,
  ...parts.map((k) => P[k]),
  'participant "UnitOfWork (repositories)" as Repo', 'database Database as DB', '',
];
fs.writeFileSync(out, [...head, ...body, '@enduml', ''].join('\n'), 'utf8');
