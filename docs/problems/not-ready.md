# `not-ready`

| | |
|---|---|
| **Type** | `https://w3id.org/varve/problems/not-ready` |
| **Title** | The server is not ready. |
| **Status** | `503` |
| **Members** | `management`, `datasets`, `retention`, `writesRefused` |

`GET /health/ready` while a dataset that should be open is not, a projection is failed or behind `Varve:Health:ReadyLag`, or the host is draining; `datasets` lists each with its state, role and reason (ADR 0113).

`management` states the instance's part in its fleet (ADR 0163 point 13): its
`role` in the system dataset (`writer`, `follower` or `superseded`), the
`epoch`, the applied `position`, the `lag` behind the system tail, and the
`bootstrap` state. The instance is also not ready when its role is
`superseded`, its bootstrap operators differ from the recorded ones
(`mismatch`), or its lag exceeds `Varve:Fleet:AllowedLag`.

`retention`, present when a dataset in an object store has reader records, gives per dataset the bytes the store keeps of extent sets no catalog names and what each reader record holds of them (ADR 0162); it is reported for the operator and is never itself a reason to be unready.

`writesRefused`, present when a dataset's last write was refused because its storage had no space, names each such dataset with [`storage-full`](storage-full.md) (ADR 0214). Reads go on and the dataset's next write tries the storage again by itself, so it is never itself a reason to be unready either; the ready answer carries the same object.

## What to do

An operator: read `datasets` and `management`, which give each reason, then:
- a dataset failed or behind: its reason says why; `Varve:Health:ReadyLag`
  sets how far a projection may lag;
- a dataset `opening`: this instance is opening it, and a file dataset may be
  waiting for a lease another process holds, up to `Varve:Lease:WaitFor`
  (ADR 0116). `varve lease` names the holder. If the open fails, the dataset
  is `failed` with why, and it stays `failed` while it is tried again;
- `bootstrap` `mismatch`: start the system writer once with `varve serve
  --record-bootstrap`, or put `Varve:Manage:BootstrapOperators` back;
- `superseded`, or a lag past `Varve:Fleet:AllowedLag`: check
  `Varve:Fleet:Writer` on each instance ([The fleet](../operator/fleet.md#readiness));
- a drain: nothing; the instance is stopping.

Every problem is `application/problem+json` (RFC 9457) with `type`, `title`
and `status` as above, `detail` when there is more to say, and `instance`,
the request id the response also carries as `Varve-Request-Id` (ADR 0119).
The shape is fixed by `ProblemCatalogue` in `Varve.Protocol`, which a test
holds to this page.
