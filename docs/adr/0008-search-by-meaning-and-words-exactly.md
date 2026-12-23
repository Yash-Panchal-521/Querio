# 8. Search by meaning and by words, exactly

**Status:** Accepted, 2026-12-23. Replaces the HNSW index chosen in
[ADR 0001](0001-store-embeddings-as-halfvec.md); the rest of that decision stands.

## Context

A question has to find the few passages that answer it, among one organization's documents, in a
table that holds everybody's.

Embeddings find "time off after a birth" under "Parental leave". They are poor at the things
people copy out of documents: a clause number, a part number, an error code. Text search is the
other way round.

## Decision

Rank the organization's passages twice, by cosine distance and by Postgres full-text search, and
merge the two lists with **Reciprocal Rank Fusion**. Six passages go to the model.

- **Fusion uses positions, not scores.** Cosine distance and `ts_rank_cd` are not on the same
  scale, and weights to reconcile them would need tuning again for every embedding model.
- **The word index is a generated column.** The database keeps `search_vector` in step with the
  text, so no code path can store a passage that cannot be found. Headings weigh more than body.
- **Any of the question's words will do**, best match first. Requiring all of them means "how long
  is parental leave" only finds passages that also say "long".
- **If the question cannot be embedded within ten seconds, words are used alone.** Ingestion
  shares the embedding allowance and can hold it for a minute. A slightly worse answer beats none.

### The vector search is exact

ADR 0001 put an HNSW index on the embeddings. It is dropped here, before anything ever used it.

The index covers every organization and is searched _before_ the filter on organization applies. A
test that put four hundred of one organization's passages next to one of another's found the
smaller organization's passage on some runs and missed it on others, with pgvector's iterative
scan switched on. A search that occasionally says "not in your documents" about something that is
there is the worst fault this product can have, because nobody can tell it happened.

Measuring every passage the organization owns has no such failure, and at this size it is not slow:

| Passages in the organization | Exact search |
| ---------------------------- | ------------ |
| 5, beside one of 30,000      | under 0.1 ms |
| 6,000                        | 2 ms         |
| 30,000                       | 11 ms        |

Measured on a development laptop with random 768-dimension vectors, already in memory. Neon's free
compute is slower and the first query after a wake-up reads from disk, so expect several times
that; it is still small beside the seconds a model takes to write.

## Keeping organizations apart

The rankings are raw SQL, which the tenant filters do not cover. So there are two barriers rather
than one: the SQL names the organization itself, and returns nothing but ids, which are then loaded
through the filtered sets. A mistake in the SQL costs an answer, not somebody else's text.

## Consequences

- Dropping the index also returns its space, about 2 KB a passage, on a database capped at half a
  gigabyte.
- **Revisit when one organization passes roughly 100,000 passages.** That is about the size of the
  whole free database today. The answer then is an index per large organization, or partitioning by
  organization, rather than one index over everyone.
- Text search is configured for English. Other languages are still found by meaning, less well by
  words.
