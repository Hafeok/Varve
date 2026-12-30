# 0258 — Commits signed by their writer: a signature inside the commit header, which a replica verifies before it appends

## Status

**Proposed — filed unaccepted by the session for #478, 2026-12-30** (ADR
0066). Acceptance is the maintainer's act on the pull request.

**Supersedes in part**
[ADR 0014](0014-header-chain-and-divergence.md): its exclusion of signing
("Sign the chain", *Alternatives considered*), and the sentence that nothing
signs the chain, for a commit that is signed. Everything else in 0014 stands.
Its ruling `ChainDetectsDoesNotAuthenticate` also stands as worded: the chain
alone authenticates nobody, and here the signature does that.

Records decision set
[`commits-signed-by-their-writer`](../decisions/commits-signed-by-their-writer.md).
This pull request is docs only. No code cites these rulings yet.

## Context

ADR 0014's chain shows that two logs are, or are not, the same history. It
does not show who wrote one: anyone who can write the directory can rebuild
every header and produce a chain that verifies. That was enough while a copy
came from a store its reader already trusted. It is not enough when a replica
takes commits from a peer that only relays them (ADR 0257), or when an auditor
is handed a copy.

ADR 0014 set signing aside as its own decision, because it needs a key, and
custody, rotation and revocation of it. Four facts shape the answer:

- **A commit's hash is known only once its header is complete.** A signature
  over that hash cannot be in the header it signs.
- **The log is never rewritten** (specification §2). A missing or wrong
  signature stays missing or wrong.
- **Whatever can identify a person is a term, never an inline string** (§1),
  so that it can be private in erasure mode.
- **Signed checkpoints (#292) do not answer this.** They cover final positions
  only, lag the head, are written on events, and say who vouches for a tree,
  not who wrote a commit. A replica at the tail needs an answer per commit.

### What the BCL offers

| | .NET 10 | .NET 11 | Browser |
|---|---|---|---|
| ECDSA P-256 | every desktop, server and mobile platform | the same | no: `ECDsa.Create` is marked unsupported |
| Ed25519 | no | no: X25519 key agreement only | no |
| ML-DSA | OpenSSL 3.5, recent Windows | the same | no |

Sources: Microsoft's [platform table](https://learn.microsoft.com/dotnet/standard/security/cross-platform-cryptography)
and [.NET 11 library notes](https://learn.microsoft.com/dotnet/core/whats-new/dotnet-11/libraries),
and the attributes on `ECDsa.Create` in the 10.0.16 runtime. The Ed25519 API
([dotnet/runtime#63174](https://github.com/dotnet/runtime/issues/63174)) was
approved in May 2026 and is still open: the team wants two conforming platform
implementations, and has one. **So the move to .NET 11 (#427) does not bring
Ed25519.**

## Decision

```mermaid
flowchart LR
  subgraph W["Writer's sequencer"]
    H["header fields<br/>prev, content, signer, algorithm"] --> M["message<br/>context, dataset id, header so far"]
    M --> S["host's signer"]
    S --> F["complete header<br/>fields + signature"]
    F --> HH["header hash<br/>= next commit's prev"]
  end
  F -- "record bytes, unchanged" --> C
  subgraph R["Replica, before it appends"]
    C["chain check<br/>ADR 0014"] --> V["signature check"]
    V --> T["host's trust rule<br/>key, position"]
    T -- accepted --> A["append"]
    T -- refused --> X["nothing appended"]
  end
```

**1. The signature is inside the commit header, over the header without it.**
This is how git signs a commit. The signer signs every header field except the
signature's own bytes. The header hash then covers all of them, signature
included, and is the next commit's `prev` as before.

- Every field is known before signing: the sequencer has the position, the
  timestamp, `prev` and `content` when it builds the header.
- `prev` is signed, so a signature at P covers the whole history below P as
  the signer saw it. `content` is signed, so it covers the delta and the
  allocations.
- Once a later commit exists, the signature cannot be removed or replaced
  without breaking the chain.
- The record's bytes carry it. A copied directory, a shipped object (ADR
  0184), a pulled tail (ADR 0257) and a leaf of #292's tree need no change.

**2. The signed message names its purpose and its dataset.**

```
message = "varve/commit-signature/v1" ‖ 0x00 ‖ dataset id (16 bytes) ‖ header bytes before the signature
```

The header does not hold the dataset id, and every dataset starts from the
same genesis value. Without the id, one dataset's first commits would verify in
another. The context string keeps a key that also signs checkpoints from having
one signature read as the other.

**3. A signed commit has commit header version 2. An unsigned one keeps
version 1, byte for byte.** Version 2 is version 1 with these fields after
`content`:

| Size | Field |
|---:|---|
| 8 | signer: the id of the key's term, allocated by this commit or an earlier one |
| 2 | algorithm: `1` = ECDSA P-256 with SHA-256 |
| 2 | signature length `n`, 64 for algorithm 1 |
| n | signature |

- Both versions are read for ever, and one log may hold both.
- Data, Settings and Erasure commits, and a bulk load's one commit, are signed
  alike. The unit is the commit, never the record or the flush, since a batch's
  boundary is not observable in the log (specification T1).
- **A build that reads only version 1 refuses the log at the first signed
  commit.** That is safe. Today it reports it as a log that does not verify,
  which reads as damage. See *Plan*.

**4. One algorithm: ECDSA over P-256 with SHA-256.** The signature is `r ‖ s`,
32 bytes each, big-endian, with `s` at most half the group order. A signer's
high `s` is replaced by `n − s` before it is stored, and a verifier refuses a
high one.

- The low-`s` rule is needed here. For every valid `(r, s)`, `(r, n − s)` also
  verifies, and anyone can compute it. As the signature is inside the hashed
  header, a relay with no key could otherwise turn a genuine head commit into
  a second valid commit with another hash. A replica that took it could never
  accept the real next one.
- The algorithm is a property of the key. A commit whose algorithm is not its
  key's is refused, so nothing is negotiated.
- Ed25519 gets the next number when the BCL has it, by its own decision.

**5. A key is named by an IRI: its RFC 9278 thumbprint.** The signer field
refers to the term

```
urn:ietf:params:oauth:jwk-thumbprint:sha-256:<base64url of the key's RFC 7638 thumbprint>
```

- The name is computed from the public key, so no registry assigns it, and a
  verifier checks that a key it was given is the one named.
- It is a term like the agent's: allocated once, eight bytes a commit after
  that, and a node the dataset can hold statements about, such as which device
  holds the key.
- **The key names a writer, not a person.** The agent stays what it is, a
  statement by the writer about on whose behalf it wrote. A signature proves
  that the writer said so. It does not prove that the agent did.
- **A signer's term is never private.** Shredding it would not hide the key:
  the public key can be recovered from an ECDSA signature and its message, up
  to a few candidates. So a dataset in erasure mode must not use one key per
  person, and the operator guide says so.

**6. The host supplies the signer. The private key never enters the store.**

```csharp
public interface ICommitSigner
{
    CommitKey Key { get; }   // public key, algorithm and IRI
    ValueTask<int> SignAsync(ReadOnlyMemory<byte> message, Memory<byte> signature, CancellationToken cancellationToken);
}
```

- It takes the message and not its digest, because WebCrypto's ECDSA hashes
  for itself. It is asynchronous for WebCrypto and for hardware keys.
- `Varve.Store` ships an implementation over the BCL's `ECDsa`.
- **The store checks every signature before it appends the commit.** A broken
  signer would otherwise write commits that every replica refuses for ever. A
  failed or wrong signature refuses the request, and nothing is written.

**7. Once the head is signed, the store writes no unsigned commit** unless the
open says that signing ends here. One commit written by a process that was
started without its signer would stop every replica that requires signatures,
and the log cannot be repaired. A dataset may start signing at any position:
its first signature covers everything before it.

**8. The store checks signatures. The host decides trust.**

| The store | The application |
|---|---|
| builds the message, checks the bytes and the low-`s` rule | holds private keys, and rotates them |
| checks that a key matches its IRI and its algorithm | says which keys may write, over which positions |
| asks the host's rule about each commit, and refuses on no | binds a key to a device, a person or an agent |
| names the position, the key and the reason | decides what to do about a refusal or a fork |

The host's rule receives the key's IRI, the position and the claimed
timestamp. It answers with a public key, or with no.

- **Rotation** needs nothing in the log: the next commit names another key. A
  statement in the dataset, signed with the old key, that names the new one is
  a good practice for the application, and the store does not interpret it.
- **Revocation** is by position, never by timestamp, because a thief's clock
  says what the thief wants. The replica that saw position P before the key
  was lost trusts the key to P and no further.
- **The rule is the verifier's own.** It is not a dataset setting. A verifier
  that asked the log whether to verify it would believe a forged log that
  said no.

**9. A replica checks before it appends.** Where it verifies the chain (ADR
0257), it takes one of two policies:

| Policy | Unsigned commit | Signed commit |
|---|---|---|
| `Ignore`, the default | appended | appended, and reported as not checked |
| `Require` | refused | appended only when the signature verifies and the host's rule accepts the key |

- A refusal appends nothing: not the commit, nor any after it.
- A replica never signs, re-signs or strips a commit.
- An open checks the chain as it does today and no signatures.
  `LogSignatures.VerifyAsync` checks a range on request. An operator runs it on
  a copy that arrived as files.

**10. A signature that was not checked is never reported as valid.** The
answers are valid, invalid, key not accepted, unsigned, and not checked. A
browser has no BCL ECDSA. Until a host supplies a WebCrypto verifier, `Ignore`
reports not checked there, and `Require` fails at open.

**11. A commit's signature follows the raw commit's grant.** It is served only
where the raw commit is. A reader under row rules (ADR 0238) gets neither the
signature nor the header, because `content` would let them confirm a guess
about quads they may not see. #292 rules the same for proofs.

### What a signature proves, and what it does not

- **It proves** that a holder of the key wrote this commit, at this position,
  on top of exactly this history.
- **It does not prove that the log is complete.** A relay can hold back the
  newest commits, and what it hands over still verifies. A checkpoint the
  replica holds from elsewhere (#292) shows that.
- **It does not prevent a fork.** Two valid signatures at one position with
  different header hashes prove that there is one. `FindDivergenceAsync`
  locates it. They do not prove bad faith: a superseded writer, or one that
  lost an unflushed tail and wrote again, leaves the same evidence.
- **It does not prove the time,** which is the writer's claim.
- **One commit alone does not show its meaning.** Its quads are ids that
  earlier commits allocated.

## How it fits #292

| | Commit signature | Signed checkpoint (#292) |
|---|---|---|
| Says | who wrote this commit | who vouches for this history at this size |
| Signed by | the writer | an operator or a witness |
| Covers | every commit, the head included | final positions |
| Stored | in the commit | beside the checkpoint, addable later |
| Default | off | off |

Neither replaces the other. This ADR also answers half of #292's plan
question 6: of the `signed-note` types, the BCL can produce ECDSA (`0x02`) and
not Ed25519 (`0x01`).

## Alternatives considered

### Where the signature goes

- **A file beside the log.** No format change, but a crash between the two
  writes leaves commits without a signature. Signing them at the next open
  would sign whatever the directory then holds. Every way of copying a log
  would also have to carry a second thing.
- **In the next commit.** The newest commit is never verifiable, and an idle
  dataset stays that way.
- **In the record, outside the header hash.** A batch could then be signed in
  parallel, and the low-`s` rule would matter less. Rejected because a relay
  could strip or swap a signature and leave no trace in the chain.
- **As an attachment on the same commit.** An attachment is a term, its
  allocation is in the body, and `content` covers the body. The signature
  would have to sign itself.
- **Signed checkpoints only.** See the table above.
- **The client signs its request.** This is the strongest claim about the
  agent. Rejected here because the log records the effective delta and not the
  request (I2). The request would have to be stored too, in a canonical form
  that handles blank nodes. An application can do this today and attach the
  result.

### The algorithm

| | Verdict | Why |
|---|---|---|
| **ECDSA P-256, BCL** | **chosen** | No dependency, AOT-safe, constant time by the platform. The curve that Android's StrongBox lists for signing, and one that WebCrypto has. |
| Ed25519, a managed package | rejected | Signing handles a secret, so it needs constant-time field arithmetic. A package needs an ADR, a licence and AOT review, and trust in code few people have audited. |
| Ed25519, our own code | rejected | ADR 0028 already refused a hand-written cipher for the same reason. A verifier alone handles no secret and would be less risky, but with nothing to sign it is no use. |
| Ed25519 over libsodium | excluded | Native asset, constraint 1. |
| ML-DSA | not yet | Depends on the platform's version, and 2,420 bytes or more a signature. The algorithm field leaves room. |

What P-256 costs against Ed25519: each signature needs a fresh secret nonce,
which the platform supplies, and the low-`s` rule has to be ours.

### The rest

- **The public key, or an inline thumbprint, in every header.** It could be
  checked without a dictionary. Rejected by specification §1, and it costs 32
  bytes or more a commit where an id costs 8.
- **COSE, JWS or X.509 in the log.** Each brings a parser and algorithm
  negotiation into the verification path. A host's trust rule can use
  certificates without the log knowing.
- **A dataset setting that requires signatures.** See decision 8.

## Consequences

- **Size.** 76 bytes a signed commit, on a fixed cost of about 272. A key's
  first use adds its term, about 100 bytes.
- **Time.** Measured on one core of a 2.1 GHz Xeon with .NET 10.0.16 and
  OpenSSL 3.0: 20 to 26 µs to sign, 60 to 78 µs to verify. A writer does both,
  so about 0.1 ms a commit. A replica that checks a million commits spends
  about a minute.
- **Signing is serial.** Each commit's `prev` covers the signature before it,
  so a batch's commits are signed one after another inside the sequencer. A
  local key is fine. A key service at 10 ms a call caps a dataset at about 100
  commits a second, group commit or not. The guide recommends a local key that
  such a service has certified.
- **A slow signer holds the sequencer,** as a slow validator does (ADR 0017).
  Staging, synchronous today, has to await it.
- **Turning signing on is one-way for old readers.** Every reader of the log
  is upgraded first.
- **A `Require` replica stops at the first commit it refuses.** Only a change
  to its own rule moves it.
- **The log's bytes no longer follow from its input alone,** as ECDSA is
  randomised. Specification §2 asks only that one log gives the same files
  everywhere, and that holds. A test that compares whole logs uses a fixed
  signer.

## Plan

Two slices, each ending in passing tests. The first does not wait for ADR 0257.

1. **The format and the writer.** Header version 2, the signer contract, the
   BCL signer, decision 7's guard and `LogSignatures.VerifyAsync`.
2. **The replica.** The policy and the trust rule at ADR 0257's step.

Not in either: a server that signs, where a key's custody has to fit ADR 0037
and ADR 0137, and a WebCrypto signer in `Varve.Store.Browser`. Each needs its
own issue.

**One item belongs before the 1.0 freeze,** as #340 did for `proof/`: a commit
header of a version above the reader's own is refused as an unsupported format
that names both versions, and not as a log that does not verify. Without it,
every 1.0 reader will call a signed log damaged.

### The gate

- Any one-byte change to a signed header, its body or its signature is refused,
  at every offset.
- `(r, n − s)` is refused. So is a signature moved to another dataset, another
  position or another key.
- Generated logs that mix signed and unsigned commits and several keys read
  the same as unsigned logs with the same operations.
- A log without signatures has the bytes it has today (ADR 0216's fixtures).
- A signer that fails, hangs until cancelled or returns wrong bytes leaves the
  log as it was, alone and in the middle of a batch.
- A `Require` replica has appended nothing of the commit it refuses.
- Fixed vectors made by another implementation, pinned with hashes.
- An AOT and a WASM smoke test: the first signs and verifies, the second
  reports not checked.
- The write benchmark, with signing off and on.

### What else must change, on acceptance

- **Specification.** `log-and-projection-model.md`: the signer in §1's `meta`
  (I3 then covers its allocation), signing in T1 step 7, and I6.
  `storage-format.md`: §4.5.
- **ADR 0014:** its Status line, done here.
- **The format inventory (ADR 0216):** a row for header version 2, and its
  fixture with the release that writes it.
- **#292:** its signer uses this key type and IRI, with its own message.
- **The public API baseline** of `Varve.Store`, and the operator guide: keys,
  rotation, revocation and the order of an upgrade.

## Checks

- **Checked against the accepted ADRs.**
  - **0014**: superseded in part, as above.
  - **0011, 0017**: signing is in the sequencer, after the validators.
  - **0013**: one signature per commit, in its closing record.
  - **0021**: no setting is added, and decision 8 says why.
  - **0028**: its refusal of hand-written primitives is followed.
  - **0128**: the delta format is unchanged. It is not the signed bytes, so
    its reader cannot check a signature.
  - **0136, 0179, 0185**: each writer signs with its own key. A handover and a
    promotion change nothing in the log's rules.
  - **0184**: ships the bytes as they are.
  - **0216**: an unsigned commit's bytes do not change.
  - No conflict.
- **Drafted beside** ADR 0256 and ADR 0257, both unaccepted. Decision 9 relies
  on 0257 verifying a commit before it appends it.
- **Layer ownership.** `Varve.Store`, layer 4. Its contracts use BCL types and
  the store's own.
- **AOT, trimming, WASM.** No reflection. The browser limit is decision 10.
- **Analyzer rule.** None.
- **Open questions owned.** None.
