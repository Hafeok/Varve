# The pull-tail log sync ADR

> **Recorded contemporaneously**, by the session that did the work, under
> [ADR 0033](../adr/0033-commit-traceability.md). The prompt is verbatim. The
> transcript itself is held by the maintainer.

| | |
|---|---|
| **Issues** | [#480](https://github.com/Hafeok/Varve/issues/480) (opened, the work log). Related: [#476](https://github.com/Hafeok/Varve/issues/476), [#477](https://github.com/Hafeok/Varve/issues/477), [#478](https://github.com/Hafeok/Varve/issues/478), [#479](https://github.com/Hafeok/Varve/issues/479), [#292](https://github.com/Hafeok/Varve/issues/292) |
| **Pull request** | the ADR's, docs only, from `claude/project-thread-rk7c57` |
| **Date** | 2026-12-30 |
| **Tool** | Claude Code, a cloud session in a thread of the maintainer's project |
| **Model** | `claude-opus-5-6`, from the session's own metadata |
| **Session identifier** | `session_01NbWSYQNFTPUMMkxLkkLoSR` |
| **Branch** | `claude/project-thread-rk7c57`, from `main` at 4cef99c |
| **ADRs** | [0257](../adr/0257-pull-tail-log-sync.md) (filed unaccepted) |

## The prompt

A coordinating session had listed which findings of a fit assessment belong
in Varve, "a pull-tail API that resumes by position and carries the hash
chain" among them, and asked whether to start on them. The maintainer
answered:

> Yes all of them

The coordinating session then gave this session its part:

> Draft an ADR, proposed and checked against accepted ADRs (0129 commits feed, 0184 shipping), for a transport-neutral pull-tail API: "give me everything after position N" with the hash chain preserved, so a replica can rebuild a verifiable log and resume after a dropped link. It must work without a server or an object store, for example peer to peer. Today ShipAsync only fills empty storage, and the feed drops the chain. A probe showed that ISegmentStore plus ITailingStorage plus OpenFollowerAsync can do byte-offset resume. Include verify-before-append. Open it as a PR.

## The report

**The ADR departs from the prompt's starting point in one thing.** The probe
it names resumes by byte offset in segments. The ADR resumes by position and
header hash and sends commit records, because a replica that recovers a torn
tail no longer has its source's segments.

**The probe behind it** was a throwaway test in `Varve.Store.Tests`, run once
and not kept, over a 60-commit log with small records and segments. Its
results are the second table of the ADR's Context.

**Numbers** were agreed with the two sessions drafting beside this one: 0256
for #479, 0257 here, 0258 for #478.

**The maintainer's ruling, 2026-12-30:** the ADR's one open point, whether a
replica's storage may be opened for writing, was put to him with two options.
He chose "Allow it, with no marker". It is decision 10.

**Left to the maintainer:** acceptance of the ten rulings.
