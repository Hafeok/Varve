# The Web UI's host is trimmed too, to its roots

> **Recorded contemporaneously**, by the session that did the work, under
> [ADR 0033](../adr/0033-commit-traceability.md). The prompt is verbatim. The
> transcript itself is held by the maintainer.

| | |
|---|---|
| **Issues** | [#400](https://github.com/Hafeok/Varve/issues/400) (completed); [#427](https://github.com/Hafeok/Varve/issues/427) (the ruling, question C) |
| **Pull request** | its own, from `claude/trim-web-ui-host-400` |
| **Date** | 2026-12-08 |
| **Tool** | Claude Code, a cloud session started from the desktop app |
| **Model** | `claude-opus-5-5`, configured and last served, from the session's own metadata |
| **Session identifier** | `session_01NbWSYS7eRQ5L1FqaVeKrJy` |
| **Branch** | `claude/trim-web-ui-host-400`, from `main` at 953331a |
| **ADRs** | [0200](../adr/0200-varve-webui-a-blazor-webassembly-host.md) (amended 2026-12-08, filed unaccepted and accepted 2026-12-15); [0205](../adr/0205-the-web-uis-size-budget-and-no-aot.md) (budget unchanged) |

## The prompt

The session for #427 started from the .NET 11 prompt, whose record is
[2026-12-08-issue-427-adr-latest-ga-dotnet.md](2026-12-08-issue-427-adr-latest-ga-dotnet.md).
This pull request comes from the maintainer's rulings on its plan, as pasted:

> For the .NET 11 session (#427, #430).
> The plan is accepted. Watch #430, yes. The go for the move comes after v0.1.0-preview.24 is published; until then, the two pull requests named under C and D may go ahead, since both land on .NET 10.
> A. Fix every finding; no suppression. CA2016: pass the token that is in scope; `CancellationToken.None` only where none exists, each such place listed. BL0016: a guarded interop call reports through the Web UI's existing error path; none is swallowed. Say what each catch does.
> B. Yes: build `Varve.WasmSmoke` and `Varve.Store.BrowserTests` on Mono, the runtime the Web UI ships on. Open an issue for running the browser storage tests on CoreCLR as well: say why they fail there (the project SDK, or Varve's code) and what Microsoft states about that runtime's support.
> C. Do not tune Varve's code for the runtime's growth. #400 (trim the host assembly, 88 kB measured) goes first, as a pull request of its own from `main`, on .NET 10: say what is rooted, and run the browser tests on the trimmed publish. The move then re-measures, and a dated amendment to ADR 0205 sets the budget by its rule, unaccepted.
> D. Keep the nearest decimal. Quote the XPath Functions and Operators text on casting `xs:double` to `xs:decimal`. Then make the answer independent of the runtime: `Varve.Xsd` converts from the double's bits with its own arithmetic, rounding to its eighteen fractional digits, with tests that pin `1.23e0`, `0.1e0`, the largest and smallest values and the ties. A pull request of its own from `main`, on .NET 10, with the change named in the changelog. Check the result is identical on CoreCLR and on Mono in the browser.
> E. The base image moves to 26.04 within the move, with a dated note on ADR 0111 and a line in the release notes.
> F. Interleave old and new on one runner, at least ten repeats per row, median and spread reported. A row blocks the move when it is worse by 10% or more consistently across the repeats. Smaller differences are reported as not detectable here, for #376.
> G. Follow ADR 0031's precedent for ADR 0008's set.
> Also: open an issue for `Varve.Inference.Closure` colliding with `System.Runtime.CompilerServices.Closure` in user code that imports both, with the options before the API freeze. Link it from #15. Do not rename anything.

## The report

**The change.** The host `Varve.WebUi` is marked `IsTrimmable`. Blazor's
partial mode then links it, where it used to copy it. A root descriptor,
`src/Varve.WebUi/HostRoots.xml`, roots two namespaces whole:
- `Varve.WebUi.Pages`, which holds all twelve `@page` components and the
  host's only `[JSInvokable]`;
- `Varve.WebUi.App`, because `MainLayout` reaches the router only as an
  object in a `ParameterView`.

Nothing else is rooted:
- the DI registrations and `DotNetObjectReference<T>` carry the trimming
  annotations;
- the host binds no configuration;
- the publish has no trim warning, which is an error.

The finer form #400 suggested is what is rooted here. #400's measured V3,
which rooted every namespace but the ledger and removed the attribute
instances, was not used. No attribute is removed.

**Measured** with clean publishes on .NET 10 from 953331a, using the gate's
own measure:
- first screen: 1,906.8 → 1,813.2 kB brotli (−93.6);
- lazy set: 96.6 → 96.3 kB;
- the host's `.wasm`: 682,261 → 185,109 B;
- the host's types: 2,144 → 163.

The one ledger type left is `TheWebUisPrivateAssemblies`, which a kept
`[Contract]` cites.

**Browser tests.** I ran them on both publishes, with Chromium 1243:
- 8 pass on each;
- 2 sign-in legs fail on each, because they need the OAuth2 mock container
  and there is no Docker daemon here;
- 3 legs skip, for Zitadel and the image.

CI runs them all.

**The record.** ADR 0200 has a dated amendment, filed unaccepted. The set
gains `TheHostIsTrimmedToItsRoots`, unaccepted and not cited, so the pull
request is not red on `CS0618`. ADR 0205's budget is unchanged: the move
re-measures and amends it.
