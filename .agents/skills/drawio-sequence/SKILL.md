---
name: drawio-sequence
description: Draw UML sequence diagrams as draw.io (.drawio) files for G54 flows — trace the real controller → service → UnitOfWork → DB code, then generate the diagram with proper UML conventions (actor/boundary/control/entity lifeline icons, activation bars, sync/return arrows, alt/loop/opt frames, an "sd" frame, and footer symbols closing every lifeline). Use this whenever the user asks to draw/vẽ a sequence diagram, luồng, flow, or interaction diagram, wants a diagram in drawio/diagrams.net, or wants to document an API/feature flow (allocation, import, approval, login…) for reports or SRS/SDD docs — even if they don't say "sequence" explicitly.
---

# draw.io sequence diagrams

Produce a `.drawio` file that opens cleanly in draw.io / diagrams.net / the VS Code Draw.io extension and follows UML 2 sequence-diagram conventions. Diagrams go in `docs/diagrams/<flow-name>-sequence.drawio`.

The layout math (coordinates, activation bars, frame sizes) is mechanical and error-prone by hand, so describe the flow as a JSON spec and let `scripts/build_sequence.js` lay it out. Your job is getting the *content* right.

## Workflow

1. **Trace the real flow in code** before drawing — a diagram that disagrees with the code is worse than none. Start at the controller endpoint (route + HTTP verb), follow into the BLL service, note each repository / `IUnitOfWork` call, each validation that throws, and the transaction boundary. Use GitNexus `query`/`context` or grep for the controller and service methods.
2. **Write the spec** (format below) to a scratch path outside the repo, e.g. `/tmp/<flow>.json`. `examples/allocate-departments.json` is a complete worked example — copy its shape.
3. **Generate**:
   ```bash
   node .claude/skills/drawio-sequence/scripts/build_sequence.js /tmp/<flow>.json docs/diagrams/<flow>-sequence.drawio
   ```
4. Tell the user the file path, summarize the lifelines and the main branches, and say the layout hasn't been visually checked unless you actually opened it.

## Conventions (and why)

- **Language: English** for all labels, unless the user asks otherwise — names must match code identifiers exactly, and mixing languages makes docs inconsistent.
- **Participant types** (robustness / ECB stereotypes, rendered with draw.io's built-in lifeline icons):
  | type | use for | G54 example |
  |---|---|---|
  | `actor` | human role | Branch Manager, HR Admin |
  | `boundary` | UI page / component, external API edge | `:TargetAllocationPage` |
  | `control` | controllers, BLL services, jobs | `:TargetAssignmentController`, `:TargetAllocationService` |
  | `entity` | repositories / `IUnitOfWork` / domain data | `:IUnitOfWork` |
  | `database` | the DB itself (box with «database») | PostgreSQL, Redis |
  Prefix object lifelines with `:` (`:ClassName`); actors have no colon.
- **Arrows**: synchronous call = solid line, filled head; return = dashed, open head (`"return": true`); async/fire-and-forget = solid, open head (`"async": true`). Returns are unnumbered.
- **Message text** = real method signature or HTTP call (`PUT /target-assignments/{id}/departments`), returns = type or status (`200 OK ApiResponse<T>`, `404 ApiResponse.Fail`).
- **Frames**: `alt` for if/else or error branches (each guard in `[ ]`), `opt` for an optional block, `loop` for iterations, `par` for parallel. Show each `throw` that maps to an HTTP error as an `alt` branch returning the status code — reviewers care about error paths.
- **Every lifeline is closed**: the script repeats the participant symbol at the bottom (actor at top → actor at bottom). Don't remove these.
- **Whole diagram inside an `sd <Title>` frame.**
- Keep it readable: ~6 lifelines, ~30 steps. If a flow is bigger, split it into several diagrams (e.g. validation vs persistence) rather than cramming.

## Spec format

```json
{
  "title": "Allocate Branch Year Target to Departments",
  "numbering": true,
  "participants": [
    { "id": "mgr", "name": "Branch Manager", "type": "actor" },
    { "id": "svc", "name": ":TargetAllocationService", "type": "control" }
  ],
  "steps": [
    { "from": "mgr", "to": "svc", "text": "Call()" },
    { "from": "svc", "to": "mgr", "text": "result", "return": true },
    { "self": "svc", "text": "validate()" },
    { "from": "a", "to": "b", "text": "BEGIN", "number": false },
    {
      "frame": "alt", "guard": "condition",
      "steps": [ ... ],
      "else": [ { "guard": "other condition", "steps": [ ... ] }, { "guard": "else", "steps": [ ... ] } ]
    }
  ]
}
```

- Participants are laid out left→right in array order; put the actor first and the DB last.
- `\n` in `text` makes a line break.
- Frames nest (a `loop` containing an `alt` is fine); the frame spans the leftmost to rightmost participant used inside it.
- Optional `"spacing"` (default 210) widens gaps between lifelines when labels are long.

## After generating

If the user asks for tweaks (rename, add a branch, change language), edit the spec and regenerate rather than hand-editing the XML — the spec is the source of truth. Keep the spec next to the diagram (`docs/diagrams/<flow>-sequence.json`) only if the user wants it versioned.
