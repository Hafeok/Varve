# The follower checkpoints ADR

> **Recorded contemporaneously**, by the session that did the work, under
> [ADR 0033](../adr/0033-commit-traceability.md). The prompt is verbatim. The
> transcript itself is held by the maintainer.

| | |
|---|---|
| **Issues** | [#479](https://github.com/Hafeok/Varve/issues/479) (opened, the work log) |
| **Pull request** | the ADR's, documents only, from `claude/project-thread-a20fda` |
| **Date** | 2026-12-30 |
| **Tool** | Claude Code, a cloud session in a claude.ai project thread |
| **Model** | `claude-opus-5-6`, from the session's own metadata |
| **Session identifier** | `session_01NbWSYT1apK67T5tpmDcoJD` |
| **Branch** | `claude/project-thread-a20fda`, from `main` at 4cef99c |
| **ADRs** | [0256](../adr/0256-a-follower-that-owns-its-derived-data-checkpoints-it.md) (filed unaccepted) |

## The prompt

The project's coordinating session proposed a list of features to the
maintainer, "Followers write their own checkpoints" among them, and asked
whether to start on them. The maintainer answered: "Yes all of them". The
coordinating session then gave this session its task:

> Draft an ADR, proposed and checked against accepted ADRs, letting a follower or replica write its own local checkpoints without writing to the log. Today a follower cannot checkpoint, so it replays its whole log on every open. In a probe, opening 100 replicas of 1,000 commits took 2.9 s without a checkpoint and 0.7 s with one. Opening a replica as writer can make a checkpoint, but it writes to the log if the copy was cut mid-record. Open it as a PR.

## The report

**The ADR.** 0256, the next free number: `main` ends at 0255. Two other ADRs
drafted the same day, on pulling a log from a peer and on signed commits, agreed
to take 0257 and 0258. Four rulings, unaccepted. The three accepted rulings it
would change stay in their sets, and the ADR gives the text they would move
with.

**The prototype.** Three lines changed in `Dataset.cs` and `Follower.cs`, with a
test of one fixed schedule, in a worktree that was removed and pushed nowhere.
It gave the ADR's numbers, and showed that a follower's open already deletes
sets its catalog does not name on a storage without `IExtentReaders`. The probe
in the prompt was another session's; its figures are not in the ADR, which
states its own.

**Not done here:** the implementation, which waits for acceptance, under #479.
