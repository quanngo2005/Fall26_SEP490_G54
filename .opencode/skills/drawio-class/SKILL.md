---
name: drawio-class
description: Draw UML class diagrams as draw.io (.drawio) files for G54 code — trace the real controller / service / interface / DTO / entity classes, then generate boxes in the project's house style (swimlane compartments, <<Interface>> headers, dashed open-arrow dependencies, dashed hollow-triangle realization, solid open-arrow associations with multiplicities, Arial 13, white fill). Use this whenever the user asks to draw/vẽ a class diagram, sơ đồ lớp, or "class diagram" of a feature, module, controller, service or DTO set, wants it in drawio/diagrams.net, or wants to document class structure for SRS/SDD reports — even if they don't say "drawio".
---

# draw.io class diagrams

Produce `docs/diagrams/<feature>-class.drawio` that matches the look of `docs/diagrams/TargetAllocationClassDiagram.drawio`. Box sizes, compartment heights and column placement are mechanical, so describe the classes as JSON and let `scripts/build_class.js` lay them out. Your job is getting the *content* right.

## Workflow

1. **Trace the real classes** before drawing — a diagram that disagrees with the code is worse than none. Start at the controller, then its injected interface, the implementing service, the repositories / `IUnitOfWork` it touches, the DTOs it takes and returns, and the entities involved. Read the signatures (GitNexus `context`/`query` or grep) rather than guessing.
2. **Write the spec** to a scratch path outside the repo (e.g. `/tmp/<feature>-class.json`). `examples/data-import.json` is a complete worked example.
3. **Generate**:
   ```bash
   node .claude/skills/drawio-class/scripts/build_class.js /tmp/<feature>-class.json docs/diagrams/<feature>-class.drawio
   ```
4. Tell the user the file path, list the classes and relationships, and say the layout has not been visually checked unless you actually opened it.

## Conventions (and why)

- **English, exact code identifiers** — names must match the code so the diagram can be checked against it.
- **Visibility**: `+` public, `-` private, `~` internal. Write members as `name: Type` and methods as `name(arg: Type): Return`, the same way the reference diagram does.
- **Interfaces** use `"stereotype": "Interface"`; the header shows `<<Interface>>` above the bold name.
- **Relationships** (`type`):
  | type | meaning | look |
  |---|---|---|
  | `dependency` | uses / injects / creates | dashed, open arrow |
  | `realization` | class implements interface | dashed, hollow triangle |
  | `inheritance` | class extends class | solid, hollow triangle |
  | `association` | holds a reference; set `label` to the multiplicity (`1`, `0..1`, `*`, `1..*`) | solid, open arrow |
  | `aggregation` / `composition` | whole-part, only when the code really owns the parts | open / filled diamond |
  `label` can also carry `<<create>>` for dependencies that construct a type.
- **Scope the diagram.** Aim for ~12–18 classes. Show the feature's own classes in full; for framework or shared types (`IUnitOfWork`, `AppDbContext`) list only the members the feature uses. Skip trivial exceptions and loggers.
- **Layout reads left → right**: controller column, then service/interface, then collaborators, then DTOs. Edges should mostly point right.

## Spec format

```json
{
  "title": "Data Import Class Diagram",
  "gapX": 140, "gapY": 70,
  "classes": [
    {
      "id": "svc", "name": "EmployeeImportService",
      "stereotype": "Interface",          // optional
      "col": 1, "row": 0,                 // grid placement; columns are laid out left → right, rows top → bottom
      "w": 400,                           // optional; otherwise sized from the longest line
      "attributes": ["- uow: IUnitOfWork"],
      "methods": ["+ CommitAsync(file: Stream): ImportCommitResultDto"]
    }
  ],
  "edges": [
    { "from": "svc", "to": "isvc", "type": "realization" },
    { "from": "prev", "to": "prow", "type": "association", "label": "*" }
  ]
}
```

- Empty `attributes` / `methods` still draw an empty compartment, as in the reference.
- `x` / `y` on a class override auto-layout for that box.
- Edges use orthogonal routing; set `"routed": false` on an edge for a straight line.
- Put classes that reference each other in neighbouring columns so edges stay short.

## After generating

To tweak (rename, add a class, move a box), edit the spec and regenerate rather than hand-editing XML. If draw.io shows crossing edges, adjust `col`/`row` first; that fixes most of it.
