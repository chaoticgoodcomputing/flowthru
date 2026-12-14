---
status: accepted
contexts:
  - /
exemplars:
  - /docs/agents/domain.md
  - /scripts/_test/adr-citations.mjs
  - /scripts/agents/hooks/on-stop/adr-sweep.mjs
---

# ADR links run one way: from the ADR to the code

Code never cites an ADR. An ADR reaches the code that practises it only through its `exemplars` frontmatter, and an agent Stop hook reminds whoever changes an exemplar to check that the ADR still describes it. This amends one decision of [ADR-0028](/docs/adr/0028-self-declaring-contexts-tiered-glossary-and-adr-frontmatter.md): code comments are no longer the exception allowed to cite ADRs. The rest of [ADR-0028](/docs/adr/0028-self-declaring-contexts-tiered-glossary-and-adr-frontmatter.md) stands.

## Why the exception went

[ADR-0028](/docs/adr/0028-self-declaring-contexts-tiered-glossary-and-adr-frontmatter.md) kept ADRs out of published documentation, but let code comments cite them, and through those comments the generated reference documentation. Its own reasoning shows the cost of that exception:

- **Citations in code go stale silently.** ADRs are renumbered when they move, and they are superseded. Nothing that reads the code notices when the ADR a comment names no longer says what the comment implies.
- **They leak into published docs.** XML doc comments are built into the reference documentation, which is published while ADRs are not. A citation there points readers at something they can't see.
- **Two directions double the upkeep.** With links from the ADR to the code and from the code to the ADR, every change has two places to keep honest, and the code side has no check that the link is still true.

`exemplars` already records the link and is checked: `_test:adr-frontmatter` requires every accepted ADR to name at least one. What was missing was a way to notice when an exemplar changes.

## Decided

- **Code and code comments never cite an ADR, linked or bare.** This covers `.cs` files, XML doc comments, `//` comments and scripts. If code needs its reasoning explained, the comment explains it in place. If the file demonstrates a decision, it goes in that ADR's `exemplars`.
- **Prose may still cite ADRs** under the rules of [ADR-0028](/docs/adr/0028-self-declaring-contexts-tiered-glossary-and-adr-frontmatter.md): a link with the full root-anchored path, and never from a `CONTRIBUTING.md`.
- **Changing an exemplar prompts a review of its ADR.** An agent Stop hook (`adr-sweep`) lists every ADR whose exemplars the branch changed since its merge-base with `main`. It stays quiet until those files change again.
- **The check is a ban.** `_test:adr-citations` rejects any ADR citation in code: an ADR number, a link or path to an ADR, or a pointer phrase such as "see the ADR". In Markdown it still requires a citation to be a link that resolves. *(2026-12-14: amended. `CHANGELOG.md` is exempt: the release writes it from commit subjects, which cite ADRs by bare number, and nobody maintains it as a page.)* It scans JSON files too, for their `"//"` comments, and fails when a published page (`docs/tutorials`, `guides`, `explanation`, `reference`) names a specific ADR, which [ADR-0028](/docs/adr/0028-self-declaring-contexts-tiered-glossary-and-adr-frontmatter.md) forbids.

## Consequences

- Existing ADR citations in code are removed, with the reasoning kept in plain words where it is still useful.
- An exemplar list that goes stale is now noticed when its files change, rather than when someone happens to read the ADR.
- Agent instructions (`docs/agents/domain.md`) state the rule. Contributors who don't use agents rely on review and on `_test:adr-citations`.
