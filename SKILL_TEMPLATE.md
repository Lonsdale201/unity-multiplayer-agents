---
name: your-skill-name
description: >-
  One paragraph that answers WHAT this skill does and WHEN the agent should
  load it. Name concrete triggers: FishNet types and members, Unity APIs,
  symptoms a developer would describe ("rubber banding", "shot fires twice
  after respawn"). Hard maximum 1024 characters, and no XML/HTML-tag-like
  angle-bracket sequences (descriptions are embedded in XML prompt blocks).
metadata:
  uma-author: "Your Name"
  uma-contact: "https://github.com/your-handle"
  uma-framework: "fishnet"
  uma-version-tested: "FishNet 4.7.5 (free), Unity 6000.6"
  uma-physics: "2d and 3d"
  uma-maturity: "stable"
  uma-last-updated: "2026-12-15"
---

<!--
Frontmatter follows the open Agent Skills specification
(https://agentskills.io/specification): only name, description, license,
compatibility, metadata and allowed-tools may appear top-level. Collection data
lives under `metadata` as quoted string -> string pairs in the uma-* namespace;
no lists or nested mappings.

uma-physics is one of:
  "none"        - networking only, no physics engine involved
  "2d and 3d"   - the rule holds for both; name the 2D and 3D API where they differ
  "2d"          - depends on Physics2D / Box2D behaviour; say so in the first paragraph
  "3d"          - depends on PhysX behaviour
-->

# Skill title

One paragraph: what the skill does, who it is for, and one sentence on what it does NOT do.

Applies to: 2D and 3D. (Or: "2D only - relies on Physics2D (Box2D) behaviour". Say it here, once, plainly.)

## When to use this skill

- The user asks "...".
- The code contains `PredictionRigidbody`, `[Replicate]`, `TimeManager.Tick`, ...
- The symptom is ...

## How it works / Workflow

Imperative steps. Code over prose; a before/after pair beats a paragraph.

```csharp
// WRONG: a brake that also erases a push queued for this tick
_body.Velocity(Vector2.zero);

// RIGHT: an opposing force through the same queue
_body.AddForce(-_body.Rigidbody2D.linearVelocity * _brakeGain);
```

## Rules

- Non-negotiable rules, each checkable from the code.
- Give the reason when it is not obvious. Mark the evidence:
  **[proven]** built, measured and in use in a game; **[experimental]** built and running but not fully validated;
  **[docs]** documentation or package source (name the version and file); **[rec]** a recommendation not yet built
  or measured.

## Traps

- **Symptom** -> cause -> fix.

## Cross-references

- `other-skill` for ...

(Three at most.)

## What this skill does NOT cover

- ...

## References

- FishNet documentation: <https://fish-networking.gitbook.io/docs/...>
- FishNet source (paths relative to the package root, version named):
  - `Runtime/Object/Prediction/PredictionRigidbody.cs` (4.7.5)
- Detailed material: `references/<topic>.md` (only when the skill is split).
