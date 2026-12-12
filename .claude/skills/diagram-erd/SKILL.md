---
name: diagram-erd
description: Use when drawing G54 database schema or ERD diagrams (grouped by feature area) into the ERD/ folder. Local override of /diagrams:diagram for ERDs - DBeaver-style tables without icons, straight connectors with 1..n / 1 / 0..1 labels, horizontal layout, generated from the EF model snapshot.
---

# G54 ERD diagrams

Overrides the generic `/diagrams:diagram` defaults (which prefer top-to-bottom) for ERDs. Style follows the team's DBeaver sample, without the column-type icons.

## Style rules (mandatory)

- **Table box**: teal-blue border, pale-yellow header (`#fdfcd3`) with dark-teal table name, bold primary-key compartment, a thin separator, then the other column names. No icons, no types.
- **Connectors**: thin teal-blue straight lines (`splines=line`, `dir=none`), never curved, no arrowheads. Self-referencing FKs are not drawn (Graphviz can only loop them as curves); the column is marked `(self-ref)`.
- **Cardinality labels** at the line ends: `1..n` on the FK table, `1` on the referenced table, `0..1` when the FK column is nullable.
- Parallel FKs between the same two tables are merged into one line (Graphviz draws parallel edges curved); the FK column pairs are in the line tooltip.
- **Compact landscape layout**: `generate_erd.py` computes the positions itself (tables packed into columns, linked tables in neighbouring columns, rows ordered to cut crossings) and pins them for `layout=neato; splines=line`. It tries 2-8 column counts and keeps the one that scores best on lines crossing tables, line length and a wide (not tall) shape. Do not switch back to `dot`/`rankdir=LR`, which stacks tall.
- Tables owned by another group are shown as stubs with only their PK.
- Engine: Graphviz via Kroki (`POST https://kroki.io/graphviz/{svg|png}`); produce both SVG and PNG. Never DBML (curved edges, SVG only).
- Output goes to `ERD/` (repo root), one file per group: `NN-group-slug.{dot,svg,png}`.

## Source of truth

Never type columns by hand. `backend/src/G54.DAL/Migrations/AppDbContextModelSnapshot.cs` is parsed by `ERD/generate_erd.py`, which owns the group list (`GROUPS`) and the style. To add or move a table, or change the look, edit that script.

## Workflow

1. Run `python ERD/generate_erd.py` (writes the `.dot` files).
2. Render each `.dot` to svg and png with `curl -s -X POST "https://kroki.io/graphviz/<fmt>" -H "Content-Type: text/plain" --data-binary @file.dot -o file.<fmt>`.
3. Check each response is HTTP 200 and the file is larger than 1 KB (an error body is saved as the file otherwise), then open one PNG and confirm lines are straight and the flow runs left to right.
4. Update the table in `ERD/README.md` if groups changed.

Kroki receives table and column names. Mention that to the user before the first render of a session.
