# The ADR for commits signed by their writer (#478)

> **Recorded contemporaneously**, by the session that did the work, under
> [ADR 0033](../adr/0033-commit-traceability.md). The prompts are verbatim
> below. The transcript itself is held by the maintainer.

| | |
|---|---|
| **Issues** | [#478](https://github.com/Hafeok/Varve/issues/478), opened by this session. Related: [#292](https://github.com/Hafeok/Varve/issues/292) |
| **Date** | 2026-12-30 |
| **Tool** | Claude Code, a cloud session. Not the maintainer's delegate (ADR 0239 point 1) |
| **Model** | `claude-opus-5-6` |
| **Session identifier** | `session_01NbWSYTMxRV9JFHxFpzaY7H` |
| **Branch** | `claude/project-thread-agn8fn`, from `main` at 4cef99c |
| **ADRs** | [0258](../adr/0258-commits-signed-by-their-writer.md), filed unaccepted; [0014](../adr/0014-header-chain-and-divergence.md), superseded in part by it |

## The prompts

The maintainer's answer to a list of proposals, signed commits among them,
that ended "Want me to start any of those?":

> Yes all of them

The task, as the coordinating session wrote it:

> Draft an ADR, proposed, for writer-signed commits that a replica can verify. It supersedes the relevant part of ADR 0014 and relates to #292 (signed checkpoints). Cover:
> - what is signed, given that a commit's hash is known only after it is written
> - the algorithm: .NET 10 has no Ed25519, so weigh ECDSA P-256 against a managed Ed25519 under the dependency and AOT constraints
> - key identity
> - what the store verifies versus what it leaves to the app
> Open it as a PR.

## The report

- **Filed:** ADR 0258 and its decision set of eleven rulings, all unaccepted.
  Docs only.
- **Checked in the code** at 4cef99c: the sequencer has every header field
  before it encodes the header, and `LogFormat.DecodeHeader` refuses an
  unknown commit header version as a log that does not verify.
- **Checked in the runtime** (10.0.16): `ECDsa.Create` is marked unsupported
  on the browser. In 1,000 P-256 signatures 505 had a high `s`, and the
  altered form `(r, n − s)` verified, which is why the low-`s` rule is there.
  Signing took 20 to 26 µs and verifying 60 to 78 µs, by a throwaway probe
  that is not kept.
- **Checked in the documentation:** .NET 11 adds X25519 and not Ed25519.
- **Numbered 0258** by agreement with the sessions drafting 0256 and 0257 the
  same day.
- **Not done:** the specification's text, which changes on acceptance, and any
  code.
