# A double cast to xsd:decimal: the nearest decimal, from the double's bits

> **Recorded contemporaneously**, by the session that did the work, under
> [ADR 0033](../adr/0033-commit-traceability.md). The prompt is verbatim. The
> transcript itself is held by the maintainer.

| | |
|---|---|
| **Issues** | [#439](https://github.com/Hafeok/Varve/issues/439) (completed); [#427](https://github.com/Hafeok/Varve/issues/427) (the ruling, question D) |
| **Pull request** | its own, from `claude/decimal-from-double-439` |
| **Date** | 2026-12-08 |
| **Tool** | Claude Code, a cloud session started from the desktop app |
| **Model** | `claude-opus-5-5`, configured and last served, from the session's own metadata |
| **Session identifier** | `session_01NbWSYS7eRQ5L1FqaVeKrJy` |
| **Branch** | `claude/decimal-from-double-439`, from `main` at 953331a |
| **ADRs** | none changed: [0051](../adr/0051-varve-xsd-scope-and-precision.md) (the decimal's precision) is applied, not amended |

## The prompt

The session for #427 started from the .NET 11 prompt, whose record is
[2026-12-08-issue-427-adr-latest-ga-dotnet.md](2026-12-08-issue-427-adr-latest-ga-dotnet.md).
This pull request comes from the maintainer's rulings on its plan (question D), as pasted:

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

**The rule**, from XPath Functions and Operators 3.1 §19.1.2.3, verbatim:
"If ST is xs:float or xs:double, then TV is the xs:decimal value, within the
set of xs:decimal values that the implementation is capable of representing,
that is numerically closest to SV. If two values are equally close, then the
one that is closest to zero is chosen. If SV is too large to be accommodated
as an xs:decimal, (see [XML Schema Part 2: Datatypes Second Edition] for
implementation-defined limits on numeric values) a dynamic error is raised
[err:FOCA0001]. If SV is one of the special xs:float or xs:double values NaN,
INF, or -INF, a dynamic error is raised [err:FOCA0002]."

**The change.** `XsdDecimal.TryFromDouble(XsdDouble, out XsdDecimal)` is new
in `Varve.Xsd`. It works from the double's bits:
- the double is `m × 2^e` exactly;
- `m × 10¹⁸` fits a `UInt128`;
- it is shifted by `e`, and the remainder decides: over half rounds away from
  zero, exactly half toward it.

It takes `XsdDouble`, not `double`, so it adds no primitive to the public
surface. It reads the bits with `Unsafe.BitCast`, which the hot-path
allow-list admits; `BitConverter` is not on it. `CastExpr` calls it in place
of `(decimal)double`.

**What changes for a user, on .NET 10:** three things, all to the spec's
answer.
- **The digits:** `xsd:decimal(1.23e0)` was `1.23` and is now
  `1.229999999999999982`. The old cast rounded to 15 significant digits.
- **Ties:** they go toward zero. The old cast went to even:
  `3 × 2⁻¹⁹` was `0.000005722045898438` and is now `…437`.
- **The range:** it is now the type's whole range, about ±1.7 × 10²⁰. The
  old cast refused everything from 10²⁰ up.

The tests on `main`'s cast fail on exactly these.

**Tests:**
- `Varve.Xsd.Tests` pins `1.23e0`, `0.1e0`, the largest double in range each
  way and the next one out, the smallest subnormal, negative zero, the
  doubles each side of 5 × 10⁻¹⁹, four ties, NaN and the infinities. The
  expected values were computed outside .NET (Python's `decimal`,
  `ROUND_HALF_DOWN`).
- The evaluator's tests run the SPARQL cast.

**Runtimes.** `tests/Varve.AotSmoke/DecimalFromDouble.cs` prints one line of
the pinned conversions. Three hosts run it and check it against one constant:
- `Varve.Xsd.Tests` (CoreCLR);
- the AOT smoke (Native AOT);
- the browser storage tests, on Mono in Chromium, on the worker and the page
  thread.

All printed the same line here.

**The changelog.** `CHANGELOG.md` is generated from the next release's
descriptor and never edited by hand. The commit names the change, and
`eng/changelog.cs --unreleased` brings it to preview.24's summary. The pull
request gives the line.
