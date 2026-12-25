# LocalRag

Ask questions about your own documents. A small AI model that runs **on your own computer** answers, using only the matching parts of your files, and tells you **which source** each statement came from.

Written in C# and .NET 10. No cloud, no API key, no data leaves your machine.

> Built as a learning and portfolio project. Every RAG (Retrieval-Augmented Generation) part was first written **by hand**, then rebuilt with Microsoft libraries, and both versions were measured on the same questions. See [Hand-built versus libraries](#hand-built-versus-libraries).

---

## Contents

1. [What it does](#what-it-does)
2. [How it works](#how-it-works)
3. [Quick start](#quick-start)
4. [Using it](#using-it)
5. [Project layout](#project-layout)
6. [Design decisions](#design-decisions)
7. [Quality results](#quality-results)
8. [Hand-built versus libraries](#hand-built-versus-libraries)
9. [Security rules](#security-rules)
10. [Limitations](#limitations)
11. [Ideas for later](#ideas-for-later)

---

## What it does

You ask: *"How many requests per minute may each API key send?"*

LocalRag finds the 5 most relevant pieces of your documents, gives only those to the model, and gets back:

> Each key may send 100 requests per minute **[1]**.

`[1]` points to a source shown beside the answer: the document, the section, and how each search method ranked it. If the documents do not contain the answer, it says so instead of guessing:

> I could not find the answer in the documents.

| Feature | Detail |
|---|---|
| File types | `.md`, `.txt`, `.docx` |
| Search | Hybrid: vector search (meaning) plus keyword search (exact words such as `ERR-4291`) |
| Answers | Streamed word by word, with numbered citations |
| Citation check | After each answer, every `[n]` is checked against the real sources |
| Index | Saved to one JSON file; only changed documents are re-embedded |
| Web page | Ask, see the sources, upload files, update the index |
| Quality | A test set of 16 questions and a command that scores it |

---

## How it works

RAG means: **find the right text first, then let the model answer from it.** The model never sees your whole library, only a few pieces.

### 1. Indexing (when documents change)

```mermaid
flowchart LR
    F[Files in documents/] --> L[Load: plain text with headings]
    L --> C[Chunk: split at headings, up to 1200 characters, 150 overlap]
    C --> E[Embed: each chunk becomes a list of 768 numbers]
    E --> S[(data/index.json)]
    C --> B[BM25 keyword index, rebuilt in memory]
    S --> V[Vector index in memory]
    V --> SN[Immutable snapshot]
    B --> SN
```

### 2. Asking (every question)

```mermaid
flowchart LR
    Q[Question] --> QE[Embed the question]
    Q --> QW[Split into words]
    QE --> VS[Vector search: top 20]
    QW --> KS[BM25 keyword search: top 20]
    VS --> RRF[Merge with RRF: keep best 5]
    KS --> RRF
    RRF --> P[Prompt: rules plus numbered sources]
    P --> M[Local chat model]
    M --> A[Answer with 1 and 2 citations]
    A --> CK[Citation check]
```

### 3. The same thing as a sequence

```mermaid
sequenceDiagram
    participant U as Browser
    participant A as API (ASP.NET Core)
    participant S as Snapshot
    participant O as Ollama
    U->>A: POST /api/ask
    A->>O: embed the question
    A->>S: vector + keyword search, merge
    A-->>U: event "sources" (with both ranks)
    A->>O: chat with the 5 sources
    loop pieces of the answer
        O-->>A: text piece
        A-->>U: event "token"
    end
    A-->>U: event "done" (full answer + citation check)
```

### The words you will meet

| Word | Plain meaning |
|---|---|
| **Chunk** | A piece of a document, small enough to fit in a prompt, with its heading path kept |
| **Embedding** | A list of numbers that describes the *meaning* of a text. Similar meaning, similar numbers |
| **Vector search** | Finds chunks whose numbers are closest to the question's numbers (cosine similarity) |
| **BM25** (Best Matching 25) | Keyword scoring: rare words that appear in a chunk count more. Good for exact terms |
| **RRF** (Reciprocal Rank Fusion) | Merges two ranked lists by position: score `1 / (60 + rank)` per list. Used because the two score scales cannot be added |
| **Snapshot** | A frozen copy of the index. A refresh builds a new one and swaps it in, so a running search is never disturbed |
| **SSE** (Server-Sent Events) | The server pushes the answer to the page piece by piece over one HTTP response |
| **Hit rate at 5** | Share of questions where the right chunk was in the top 5 |
| **MRR** (Mean Reciprocal Rank) | Average of `1 / rank` of the right chunk. 1.0 means always first |

---

## Quick start

### You need

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Ollama](https://ollama.com), running (`ollama serve`, or the desktop app)
- About 3 GB of free memory for the models. Tested on an Apple M2 with 8 GB.

### Steps

```bash
git clone https://github.com/a-k-a-s-h-r/rag-system.git
cd rag-system

# one time: download the two models
ollama pull llama3.2:3b
ollama pull nomic-embed-text

# build and run the tests (the tests use fake models, Ollama is not needed)
dotnet build
dotnet test

# start the web app
dotnet run --project src/LocalRag.Api
```

Open **http://localhost:5058**. On the first start the sample documents are embedded (a few seconds), then the index is saved to `data/index.json`.

Settings are in [src/LocalRag.Api/appsettings.json](src/LocalRag.Api/appsettings.json): the documents folder, the index file, the Ollama address and the two model names. If you change the embedding model, the saved index is rebuilt automatically.

---

## Using it

### The web page

Type a question. You see the answer appear piece by piece, then the sources. Each source shows its document, section, and its **vector rank** and **keyword rank** (`-` means that method did not return it). Use the upload box to add a file, then press **Update index**.

> Screenshot: not included yet. The page has not been checked in a real browser by the author. Add one at `docs/screenshot.png` after trying it.

### The API

| Endpoint | What it does |
|---|---|
| `GET /api/status` | Is Ollama reachable, are the models installed, how many chunks, which snapshot version |
| `GET /api/search?q=...` | Hybrid search only, no model call |
| `POST /api/ask` | Search, then stream the answer (SSE events: `sources`, `token`, `done`, `error`) |
| `POST /api/documents` | Upload one file (field name `file`). Does not change the index |
| `POST /api/ingest` | Rebuild the index for added, changed and deleted files |

```bash
curl "http://localhost:5058/api/search?q=ERR-4291"
curl -N -X POST http://localhost:5058/api/ask \
     -H "Content-Type: application/json" \
     -d '{"question":"What is the home office allowance?"}'
```

### Add your own documents

Put `.md`, `.txt` or `.docx` files in `documents/` (or upload them), then call `POST /api/ingest` or press **Update index** on the page. Only new or changed files go to Ollama.

### Console tools

```bash
# hand-built version
dotnet run --project src/LocalRag.Eval -- evaluate-search      # scores the three searches, no chat model
dotnet run --project src/LocalRag.Eval -- evaluate-answers     # whole pipeline, one question at a time
dotnet run --project src/LocalRag.Eval -- ask "your question"

# library version (Step 11)
dotnet run --project src/LocalRag.Libs -- evaluate-search
dotnet run --project src/LocalRag.Libs -- evaluate-answers
```

Results are written to `eval/results/` as JSON. `evaluate-answers` also takes `--only q01,q02` and `--num-ctx 8192`.

---

## Project layout

```
LocalRag.slnx
documents/              sample files (a made-up company handbook)
data/                   the generated index (not in git)
eval/questions.json     16 test questions with known answers
eval/results/           saved results of real runs
docs/                   study notes (local)
src/LocalRag.Core/      loading, chunking, search, storage, prompts, Ollama client
src/LocalRag.Api/       web API and the question page
src/LocalRag.Eval/      console tools, including the quality measurement
src/LocalRag.Libs/      the same system on Microsoft libraries (Step 11)
tests/LocalRag.Tests/   xUnit tests (271), no Ollama needed
```

Where to look first in `Core`:

| Folder | Read this to understand |
|---|---|
| `Documents/`, `Chunking/` | How a file becomes chunks with heading paths |
| `Search/` | `VectorIndex` (the math), `Bm25Index`, `RankFusion`, `HybridSearcher` |
| `Storage/` | Saving with a temporary file swap, hash-based updates, `IndexSnapshot` and `SnapshotHolder` |
| `Answering/` | `PromptBuilder`, `CitationChecker`, `AnswerGenerator` |
| `Web/` | Upload and origin rules |
| `Evaluation/` | Question file, rank metrics |

---

## Design decisions

| Decision | Why | Cost |
|---|---|---|
| Hand-written chunking, BM25, RRF, vector math (no RAG library) | The goal was to understand each part | More code than a library |
| Exact vector search (compare with every chunk) | At this size it is fast and simple | Does not scale to millions of chunks (that is when a vector database pays off) |
| Hybrid search | Vector search finds meaning, BM25 finds exact terms such as error codes | Two indexes to keep in step |
| RRF uses ranks, not scores | Cosine and BM25 scores are on different scales | Ignores how big the gap was |
| `search_document:` and `search_query:` prefixes | `nomic-embed-text` expects them; quality drops without them | One more rule that must be applied everywhere |
| Index saved as plain JSON, written to a temp file then swapped in | A crash cannot damage the old file; you can open and read it | Slow to load for huge indexes |
| Immutable snapshot, swapped in one step | A question and an index refresh can happen at the same time safely, with no lock on the search path | Memory for two snapshots during a refresh |
| Refusal sentence plus citation check, no minimum score | Simple; wrong citations become visible and measurable | A small model can still break the rules; the check only proves a cited number *exists*, not that the answer is right |
| Streaming with SSE through `fetch` | Answer appears at once; `EventSource` cannot send a POST | Needs a real browser to check |
| Page text set with `textContent` only | Hidden HTML in a document or an answer can never run | No rich formatting |
| Evidence-text based test | A change in chunking cannot silently break the test; the run stops if evidence is in no chunk | Evidence must be written by hand |

---

## Quality results

All numbers come from real runs, saved in [eval/results/](eval/results/). Machine: Apple M2, 8 GB. Chat model `llama3.2:3b`, `num_ctx` 8192, temperature 0.

**Test set:** 16 questions: 4 that reuse the document's wording, 5 rephrased, 3 about error codes or exact names, 4 that the documents cannot answer. The documents are small (6 files, 44 chunks).

### Search (12 answerable questions)

| Method | hit@1 | hit@5 | MRR |
|---|---|---|---|
| Vector only | 0.917 | 1.000 | 0.958 |
| Keyword only (BM25) | 1.000 | 1.000 | 1.000 |
| Hybrid, k = 20 / 60 / 100 | 1.000 | 1.000 | 1.000 |

The only difference: for `What does ERR-4291 mean?` vector search put the right chunk second.

### Answers (whole pipeline)

| Check | Hand-built (2 runs) | Library version (1 run) |
|---|---|---|
| Right chunk in the top 5 sent to the model | 12/12 | 12/12 |
| Citations all valid | 12/12 | 12/12 |
| Wrongly refused | 0 | 0 |
| Unanswerable questions refused | 4/4 | 4/4 |
| Answer contains the expected words | 11/12 | 12/12 |
| Time per answer | 1 to 6 s (first 24 s while the model loads) | mean 3.8 s (first 16.8 s) |

### What these numbers do NOT prove

- **The test is too easy.** Several searches score a perfect 1.0, so it cannot say which one is better. Do not read "hybrid is best" or "k = 60 is best" from it.
- **16 questions give a trend, not proof.** One question is about 6 points of hit rate.
- **One real failure was found:** for *"Can I try the paid plans for free, do I need a card?"* the hand-built run answered *"No, you cannot try the paid plans for free without entering your card first. [1]"*. The source says there is a 14-day free trial without a card. The citation was valid, so the **citation check could not catch it**. Only the `answerContains` check did. The library run answered this question correctly, but that is one run of a small model, not a proof that it is better.
- A 3B model can change its answer from run to run (the two hand-built runs were identical, which is luck, not a guarantee).

---

## Hand-built versus libraries

The library version (`src/LocalRag.Libs`) keeps the hand-built one untouched and is measured by the same evaluator code on the same questions.

| Part | Hand-built | Library version |
|---|---|---|
| Ollama client | `HttpClient` + `System.Text.Json` | Microsoft.Extensions.AI `IChatClient` / `IEmbeddingGenerator` through OllamaSharp |
| Load and chunk | Own loader and chunker (characters: 1200 / 150) | Microsoft.Extensions.DataIngestion `MarkdownReader` + `HeaderChunker` (tokens: 300 / 40) |
| Vector store and search | `VectorIndex` (normalize, dot product) | Microsoft.Extensions.VectorData with an in-memory store |
| `.docx` | Own reader | Same own reader, wrapped (no library reader works without an outside tool) |
| BM25, RRF, prompt, citation check, scores | Own | **Still own**: no library covers them. Hybrid search is not in the in-memory stores |
| Save and update the index, snapshots | Own | **Not available**: rebuilt on every run |

### What was measured

| | Hand-built | Library |
|---|---|---|
| Search scores (hit@5, MRR) | see above | identical |
| Chunks | 44 | 44 |
| Index time | about 3.8 s more than a warm start (whole `evaluate-search` run: 5.8 s cold, 2.0 s with the saved index) | embed 1.0 to 2.3 s plus 0.15 s load (whole run 3.4 s) |
| Code (non-blank, non-comment lines) | about 1190 (Ollama, Documents, Chunking, Search, Storage) | 243 |

The line counts are **not like for like**: the hand-built number includes saving, snapshots and updating only changed files, which the library version does not have. Times are single measurements.

### What the library hid or changed

- **Context size.** `ChatOptions` has no field for it. Ollama then uses a small default and cuts the prompt with no error. It had to be passed through a raw OllamaSharp request. Proof it works: with `--num-ctx 128` the answers broke.
- **Chunk text.** `HeaderChunker` repeats the heading lines in every chunk and returns the heading path as one string, which had to be split again (a guess at its format).
- **Chunk size is in tokens**, counted with a different tokenizer than the real models use, so 300 tokens is only roughly 1200 characters.
- **Prefixes.** A string field is embedded automatically, so the `search_document:` / `search_query:` prefixes must be written into the text by you. Forgetting them lowers quality, with no warning.
- **Maturity.** DataIngestion has no stable release yet (preview only). The in-memory store used is a community package.

### What I would choose

- **Hand-built** to *learn*, when you need exact control (chunk boundaries, prefixes, scoring), or when a library hides something that matters to quality.
- **Libraries** at work, when the team already uses Microsoft.Extensions.AI, when you need to swap a provider (Ollama, Azure, a database) without rewriting, and when a stable package covers the part. Check preview status and test the hidden settings first, as the context size shows.

The by-hand version made these surprises easy to notice: I knew what each part should do, so I could see what the library did differently.

---

## Security rules

The server listens on localhost only and has **no login**. Do not expose it to the internet.

| Risk | Rule |
|---|---|
| Hidden commands in a document (prompt injection) | Chunks are wrapped in `<source>` tags, the rules say they are data, and any `<source` text inside a chunk is neutralized. This **reduces** the risk and does not remove it |
| Upload abuse | `.md` / `.txt` / `.docx` only, at most 2 MB, safe file name (no `/`, `\`, `..`), `.docx` must start like a zip, text must be valid UTF-8 |
| Another web site posting to your local server | A POST with an `Origin` header from another site is refused |
| DNS rebinding | `AllowedHosts` is `localhost;127.0.0.1;[::1]`. Not tested against a real attack |
| Script injection into the page | Model and document text is only set with `textContent`; a Content Security Policy is sent |

---

## Limitations

- **Not tested:** the page in a real browser (only the endpoints with `curl`); a question and an index refresh at the very same moment on a running server; the security rules against a real attack; Windows paths.
- Quality numbers are from a **small, easy test** and single runs of a 3B model.
- The citation check proves a cited number exists, **not that the answer is correct**.
- Exact search over every chunk. Fine for hundreds or thousands of chunks, not millions.
- No PDF, no chat history (each question stands alone), no reranker, no login.
- The first answer after a long pause is slow while the model loads into memory. On an 8 GB machine the system can freeze for a moment; memory use was not measured.

## Ideas for later

PDF support, follow-up questions with chat history, a reranker, PostgreSQL with pgvector, harder test questions (more documents, words that do not overlap with the text), an AWS Bedrock version.
