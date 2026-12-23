# Issue tracker: Plane

Issues live in the Plane project `SSNP` (workspace XMMX), not in GitHub Issues. Work items are identified as `SSNP-<n>`, for example `SSNP-1`.

Use the Plane MCP tools (`mcp__claude_ai_Plane_XMMX__*`). Load the `plane-work-items` skill before creating or updating work items or comments.

## Conventions

- **Read an item**: `workitem` with `action: retrieve_by_identifier` and `workitem_identifier: "SSNP-1"`. List comments with `workitem_comment` `action: list`.
- **Create an item**: `workitem` `action: create` with `project_id: "SSNP"`.
- **Comment**: `workitem_comment` `action: create`. The body is HTML.
- **Labels**: apply with `workitem` `action: update` and `add_label_id` or `labels`. Use label names from `docs/agents/triage-labels.md`.
- **Category**: use the work item type (`Bug`, `Feature`, `Chore`, `Spike`, `Documentation`), not a label.
- **Close as `wontfix`**: apply the `wontfix` label and move the state to Cancelled.

## When a skill says "publish to the issue tracker"

Create a work item in the `SSNP` project.

## When a skill says "fetch the relevant ticket"

Retrieve it by identifier, then read its comments.

## Pull requests

External pull requests are not a request surface for triage. Pull requests live on GitHub (`lethek/Serilog.Sinks.NamedPipe`) and are not triaged.
