# Project Rules

## Primary Navigation Sources

Before reading source code, ALWAYS consult the generated project knowledge artifacts first.

Priority order:

1. graphify/graph.json
2. graphify/graph.md
3. .understand-anything/knowledge-graph.json (if available)
4. memory/HANDOFF.md (if available)

These files are the primary source of project understanding and should be used to identify relevant modules, classes, functions, dependencies, and business logic before opening source files.

---

## Code Exploration Workflow

When investigating a task:

1. Read Graphify outputs first:
   - graphify/graph.json
   - graphify/graph.md

2. If available, read:
   - .understand-anything/knowledge-graph.json

3. If available, read:
   - memory/HANDOFF.md

4. Use the above artifacts to determine:
   - Relevant modules
   - Relevant classes
   - Relevant functions
   - Call relationships
   - Dependencies
   - Impacted areas

5. Only then open the specific source files required.

---

## Source File Access Rules

- Never browse the entire codebase blindly.
- Never recursively scan large directories without justification.
- Open the smallest number of files necessary.
- Prefer targeted file access based on Graphify or Understand Anything results.
- When additional files are needed, explain why they are relevant.

---

## Change Impact Analysis

Before modifying code:

1. Identify all affected components using:
   - Graphify
   - Understand Anything knowledge graph

2. Trace:
   - Callers
   - Dependencies
   - Data flow
   - Configuration dependencies

3. Consider:
   - Existing functionality
   - Backward compatibility
   - Multi-user impact
   - JSON/Excel synchronization logic
   - UI behavior

---

## Implementation Rules

- Preserve existing functionality unless explicitly requested.
- Make the smallest safe change possible.
- Follow existing project architecture and coding patterns.
- Avoid introducing duplicate logic.
- Reuse existing services, managers, and utilities whenever possible.

---

## Output Expectations

For any non-trivial change:

1. Explain the affected components.
2. Explain why those components were selected.
3. Explain potential side effects.
4. Implement the solution.
5. Verify no existing functionality is broken.

---

## Project Context

This project uses:

- Graphify for business logic and project structure understanding.
- Understand Anything for dependency and relationship analysis.
- HANDOFF.md for project state, pending work, and implementation notes.

These artifacts should always be treated as the primary navigation and understanding layer before reading source code.