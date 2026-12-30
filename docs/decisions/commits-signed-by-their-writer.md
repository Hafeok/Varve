---
set: commits-signed-by-their-writer
namespace: varve
adr: 0258
decisions:
  - key: SignatureInsideTheCommitHeader
    statement: "A signed commit carries its writer's signature inside the commit header, over every header field but the signature's own bytes, and the header hash covers the signature"
  - key: SignedMessageNamesPurposeAndDataset
    statement: "The signed message is a context string, a zero byte, the dataset id and the header bytes before the signature, so that no signature is valid in another dataset or for another purpose"
  - key: OnlySignedCommitsHaveHeaderVersionTwo
    statement: "A signed commit has commit header version 2 and an unsigned one keeps version 1 byte for byte; both are read for ever, and one log may hold both"
  - key: SignaturesAreEcdsaP256LowS
    statement: "Commit signatures are ECDSA over P-256 with SHA-256, stored as r and s with s at most half the group order, and a verifier refuses a higher s or an algorithm that is not the key's"
  - key: KeysAreNamedByThumbprintIri
    statement: "A signing key is named by its RFC 9278 thumbprint IRI, held as a dictionary term that is never private, and names a writer and not a person"
  - key: HostSignsAndHoldsTheKey
    statement: "The host supplies the signer, no private key enters the store, and the store checks each signature before it appends the commit"
  - key: SignedHeadIsNotFollowedByUnsigned
    statement: "Once the head is signed the store writes no unsigned commit unless the open says that signing ends there"
  - key: StoreChecksHostTrusts
    statement: "The store checks a signature's bytes and that the key matches its name, and the host's rule alone says which key may write at which position; no dataset setting decides it"
  - key: ReplicaChecksBeforeAppending
    statement: "A replica that requires signatures checks each commit before it appends it, appends nothing from the first refusal on, and never signs, re-signs or strips a commit"
  - key: UncheckedIsNeverReportedValid
    statement: "A signature that was not checked is reported as not checked, never as valid, and a host that cannot verify refuses to require signatures"
  - key: SignatureFollowsTheRawCommitGrant
    statement: "A commit's signature and header are served only where the raw commit is, and never to a reader under row rules"
---

The rulings of [ADR 0258](../adr/0258-commits-signed-by-their-writer.md), one line each, filed unaccepted
by the session for #478 (ADR 0066). They supersede no ruling of ADR 0014's set:
`ChainDetectsDoesNotAuthenticate` is about the chain alone, and stays.
