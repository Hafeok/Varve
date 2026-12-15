# The learning track in the docs site's top bar

> **Recorded contemporaneously**, by the session that did the work, under
> [ADR 0033](../adr/0033-commit-traceability.md). The prompts are verbatim. The
> transcript itself is held by the maintainer.

| | |
|---|---|
| **Issues** | [#369](https://github.com/Hafeok/Varve/issues/369), under [#94](https://github.com/Hafeok/Varve/issues/94) |
| **Date** | 2026-12-08 |
| **Tool** | Claude Code, a cloud session started from the desktop app |
| **Model** | `claude-opus-5-5`, configured, from the session's own metadata |
| **Session identifier** | `session_01NbWSYS9EfnKVVJ6zaNkU5z` |
| **Branch** | `claude/learn-bar-94`, from `main` at 2b54362af92e7ab6326d665b488e01290594cb3d |

## The prompt

> 3. #369: yes, the learning track gets an entry in the site's top bar.
>    Record the answer on #369. Do it as a small pull request of its own
>    before part (c)'s is opened: the design spec under docs/ui/site/,
>    the generator and the contract test, with screenshots at desktop
>    and phone width in light and dark as a workflow artifact. Change
>    nothing else of the design.

## The report

- **The answer** is recorded on #369.
- **The generator.** `eng/site/SiteMap.cs` gives the learning track's row
  the bar label "Learning track". The bar is the site map's labelled
  sections in order, so the entry comes first, before Operator guide. The
  frame did not change.
- **The design spec.** `docs/ui/site/README.md` names six sections, with
  Learning track first, in the frame drawing, the bar's description and the
  narrow-screen rule. Each of the eight reference pages under
  `docs/ui/site/reference/` carries the entry in its bar.
- **The tests.** `MarkupTests` names the six labels in order. The contract
  test compares each built page's bar with its reference page. Taking the
  entry out of one reference page fails three of its tests, the learning
  track's pages among them. With the change, `Varve.Site.Tests` passes
  68 of 68, including axe-core at WCAG 2.2 AA.
- **The screenshots.** The review set (`eng/site/Screenshots.cs`) gains a
  chapter of the learning track, `learning/03-schema-without-migrations.html`.
  The docs site job takes it at 1440 and 390 wide, light and dark, and
  uploads it with the review as a workflow artifact. Locally, at 390 wide,
  the six sections wrap to two rows under the brand, as the spec's narrow
  screen rule says.
- **Nothing else of the design changed.**
