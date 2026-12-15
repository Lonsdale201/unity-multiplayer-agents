# Contributing

This collection is judged by how often a skill gives the right answer, not by how many skills it has. A short skill
that is right beats a long one that is mostly right.

## How to take part

| Intent | Use | What happens |
|---|---|---|
| A skill is wrong, outdated or triggers when it should not | **[Report a skill problem](../../issues/new?template=report-skill.yml)** | The maintainer checks it against the current FishNet / Unity release and fixes or answers. |
| A question about a skill or a pattern | **[Question](../../issues/new?template=question.yml)** | Discussion in the issue. |
| A skill that should exist | **[Request a skill](../../issues/new?template=request-skill.yml)** | The maintainer decides whether it fits and writes it. |
| A small fix (typo, dead link, version bump you re-tested) | Pull request against `main` | Reviewed and merged by the maintainer. |
| A larger change to an existing skill | Open an issue first, then a pull request | Same as above. |

New skills are written by the maintainer. Every skill here comes from a game that was built, measured and played
with the pattern it describes; that grounding cannot be checked from a pull request. If a skill is missing, a
request with the symptom, the FishNet version and the documentation you relied on is the fastest way to get it.

## Layout

- Skills live under `skills/<domain>/`. A domain may group its skills in topic folders
  (`skills/fishnet/prediction/fishnet-client-prediction/`). A new domain needs at least two skills.
- One skill = one folder. Folder name = `name` in the frontmatter = kebab-case.
- The file is `SKILL.md`, upper case. Linux runtimes are case-sensitive.
- Long material goes to `references/<topic>.md` in the skill folder; code samples to `references/` or `examples/`.
  `SKILL.md` links to them, and they are read only when the skill says so.
- Every domain has a `README.md` with a table of its skills. `skills/README.md` lists every skill in every domain.

## Frontmatter

The collection follows the open [Agent Skills specification](https://agentskills.io/specification). Allowed
top-level keys: `name`, `description` (required); `license`, `compatibility`, `metadata`, `allowed-tools` (optional).
Collection data goes under `metadata` as quoted strings in the `uma-*` namespace:

```yaml
---
name: fishnet-client-prediction
description: >-
  One paragraph, at most 1024 characters: what the skill does and when to use it.
metadata:
  uma-author: "Your Name"
  uma-contact: "https://github.com/your-handle"
  uma-framework: "fishnet"
  uma-version-tested: "FishNet 4.7.5 (free), Unity 6000.6"
  uma-physics: "2d and 3d"
  uma-maturity: "stable"
  uma-last-updated: "YYYY-MM-DD"
---
```

- **`name`**: 1-64 characters of `[a-z0-9-]`, equal to the folder name; no "anthropic" or "claude".
- **`uma-framework`**: `fishnet`, or `unity` for engine-level skills.
- **`uma-version-tested`**: the versions the skill was actually run against. It records "this worked", not a
  supported range. Update it only when you re-test. Write `(free)` or `(Pro)` after the FishNet version: the
  edition you ran is part of what was tested.
- **`uma-physics`**: `none`, `2d and 3d`, `2d` or `3d`. Most networking rules hold in both; mark `2d` or `3d` only
  when the rule depends on one engine (Physics2D runs on Box2D, 3D physics on PhysX). Say the same thing in the
  skill's first paragraph, so a reader knows before acting on it.
- **`uma-maturity`**: `stable` when the skill's core is [proven] in a game; `experimental` when the core is partly
  built, measured only in a lab, or unfinished. Single rules keep their own marks either way.
- **`uma-last-updated`**: the date of the last change to the rules, triggers or code; not for typo fixes.

### Unity versions

`uma-version-tested` records the Unity version you ran. When a skill relies on an engine or package API that does
not exist in every Unity 6 release (6000.0 onward), name the version it appeared in, next to the rule, from the
versioned Unity script reference, and mark it **[docs]**. A reader on an older editor must see it before writing
the code. Add the feature to the "Unity versions" table in the root README.

### FishNet Pro features

The collection is built on the free FishNet package, and nobody has validated a Pro feature for it yet. A skill may
name a Pro feature only as **Pro** with **[docs]**, from the documentation or the package source, and must not present
it as tested advice. A Pro rule backed by your own measurements is welcome; mark it **[proven]** and say which Pro
version you ran.

## Writing the description

The description is the router prompt: the agent reads only this when it decides whether to load the skill.

- First sentence: the task. Then the triggers: FishNet types and members (`[Replicate]`, `PredictionRigidbody2D`,
  `TimeManager`), Unity APIs, and the symptoms people describe ("rubber banding", "shot fires twice").
- Specific enough that a sibling skill does not match the same request.
- At most 1024 characters. No `<...>` sequences. Third person, "Use when ..." clauses.

## Writing the body

- **Imperative voice.** "Restore the cooldown from the reconcile state", not "the skill restores".
- **100-300 lines** for `SKILL.md`. Past 300, move detail to `references/`.
- **Code over prose.** A short wrong/right pair says more than a paragraph.
- **Mark the evidence** on rules and sections: **[proven]** built, measured and in use in a game; **[experimental]**
  built and running but not fully validated (lab or tests only, measured once, or a known open problem); **[docs]**
  documentation or package source (name the version and the file); **[rec]** a recommendation not yet built or
  measured. When in doubt between [proven] and [experimental], choose [experimental].
- **Numbers carry their conditions.** "0.45 MB/s per client" is meaningless without "7 craft, 50 Hz tick".
- **Check API claims against the installed package**, not memory: FishNet members move between 4.x releases.
  Cite the path relative to the package root (`Runtime/Managing/Timing/TimeManager.cs`) and the version.
- No emoji, no decorative headings, no marketing tone. The reader is a model and a developer in a hurry.

## Privacy and scope

- No project-internal paths, server addresses, host names, credentials, player names or personal data. A worked
  example describes the game ("a 2D dogfight, up to 12 players, dedicated server"), not its infrastructure.
- No commercial or closed source. Code samples are written for the skill, short, and MIT-licensed with the repo.
- Link official documentation and official repositories only.

## Pull request checklist

- [ ] Folder name equals `name`; only the allowed top-level frontmatter keys; all `metadata` values are quoted strings.
- [ ] The description names concrete triggers, is at most 1024 characters and has no `<...>` sequences.
- [ ] `uma-version-tested` lists versions you actually ran; `uma-physics` is set and matches the first paragraph.
- [ ] `SKILL.md` is under 300 lines, or split into `references/`.
- [ ] FishNet claims are checked against the package source of the tested version.
- [ ] No emoji, no marketing language, imperative voice.
- [ ] Cross-references (three at most) name skills that exist.
- [ ] No secrets, addresses, personal data or proprietary code.
- [ ] The domain `README.md` and `skills/README.md` list the skill.
