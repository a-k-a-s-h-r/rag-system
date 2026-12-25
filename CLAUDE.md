# LocalRag: project context

## What we are building

A RAG (Retrieval-Augmented Generation) system in C# and .NET 10. The user asks a question, the app finds the most relevant parts of their documents, and an AI model on their own computer answers using only those parts, with citations.

It is a portfolio project for GitHub and job interviews. I am a .NET full stack developer, new to RAG, and I want to understand every part.

## How to work with me

- Build one step at a time, in the order below. Do not start the next step until I say so.
- Before each step, explain in plain, easy English what we are building and why, with a real-world example.
- Keep each step small enough to read in one sitting.
- After each step, run the build and tests, show me how to try it myself, then ask me 2 or 3 interview-style questions about it.
- Before each step, show me 2 or 3 current options for that step with trade-offs, recommend one, and let me choose. Wait for my choice before writing code. Check the options against what is current (for example package versions), not only what you remember.
- After I choose, record the choice in the "Decisions already made" table before building. If it changes an earlier choice, update that row and say so.
- When there is a real design choice inside a step, tell me the options and trade-offs before writing code.
- Spell out every abbreviation in brackets the first time, for example BM25 (Best Matching 25).
- Do not use em dashes in any text, comments or documentation.
- Tell me when something is untested or when I am wrong.

## Decisions already made

These choices are suggestions, not final. Before each step I will be shown 2 or 3 options and will confirm or change the choice. This table is updated after every decision.

| Topic | Choice | Reason |
|---|---|---|
| Stack | C#, .NET 10, ASP.NET Core minimal API (Application Programming Interface) | My main skills |
| AI models | Ollama, running locally | Free and private |
| Chat model | `llama3.2:3b` | Small enough for a normal laptop; can be changed in settings |
| Embedding model | `nomic-embed-text` | Small, runs on a CPU (Central Processing Unit) |
| Libraries | Steps 0 to 10: none for the RAG parts (chunking, search and the rest are written by hand); xUnit for tests. Step 11: replace the hand-written parts with Microsoft.Extensions.AI, DataIngestion and VectorData and compare | Writing them by hand first is how I learn them; the library version then shows what the libraries save and what they hide |
| Storage | One JSON (JavaScript Object Notation) file, loaded into memory | Simple; put it behind a class so a database can replace it |
| Search | Hybrid: vector plus keyword | Vector search finds meaning, keyword search finds exact terms such as error codes |
| File types | `.md`, `.txt`, `.docx` | PDF (Portable Document Format) needs a library, so it comes later |
| Sample data | Handbook of a made-up company | I will swap in my own files later |
| Step 0 setup | Verify the existing scaffold only (build, tests, curl to Ollama); no throwaway C# smoke test | Smallest step; the C# Ollama client is Step 1 |
| Step 1 Ollama client | Hand-written `HttpClient` + `System.Text.Json`. `IChatModel` has both `AskAsync` (whole reply, `stream: false`) and `StreamAsync` (piece by piece) | Shows the real HTTP; Step 9 needs streaming; tests and Step 10 are simpler with a whole reply |
| Step 2 Document loading | `.docx` read by hand (zip plus XML, no package). Loader returns `LoadedDocument(Path, Title, Text)`; title is the first `#` heading, else the file name. `.txt` is one section; unsupported types are skipped with a log line | No dependency, shows what a `.docx` is; later steps need the path, title and text together |
| Step 3 Chunking | Hand-written chunker measured in characters (max 1200, overlap 150). A heading with no text of its own gets no chunk, its name stays in the path of the chunks below it. A paragraph over the limit is split at sentence ends, then at word boundaries. Small sections stay as their own chunk and are never merged across headings. Sample documents are lengthened so splitting and overlap are really used | Simple, easy to test, matches the plan; keeps heading paths correct; exercises the chunker on real data |
| Step 4 Vector search | Hand-written: normalize to length 1, dot product against every chunk (exact search), no package. The index adds the `search_document: ` and `search_query: ` prefixes, so `IEmbeddingModel` stays raw. Chunks are embedded in batches of 16. `topK` is a parameter (default 20). No minimum score for now (Step 10 will show if one is useful). Vectors live in memory only until Step 7. Tests use a fake embedding model | Shows the math, keeps Step 1 unchanged, keeps the prefix rule in one place; pgvector is a later idea |
| Step 5 Keyword search | Hand-written BM25 (k1 = 1.2, b = 0.75), no package (Lucene.NET stable is 3.0.3, 4.8 is still beta; SQLite FTS5 would hide the formula and pull storage forward). Tokenizer: lower case, letters, digits, and `-` or `_` inside a word stay together, so `ERR-4291` is one token. Small English stop word list. No stemming. It searches `Chunk.SearchText` without any embedding prefix. IDF (Inverse Document Frequency) is `ln(1 + (N - n + 0.5) / (n + 0.5))`, which is never negative. Chunks with no matching word are not returned. Same `SearchHit` result type as vector search | Shows the formula, keeps the exact-term strength for error codes, matches the by-hand plan and gives Step 11 a base to compare with |
| Step 6 Hybrid search | Hand-written RRF (Reciprocal Rank Fusion), score `1 / (k + rank)` summed over the lists a chunk appears in, `k = 60` as a parameter. Ranks are used, not scores, because vector scores (cosine) and BM25 scores are on different scales. Top 20 from each method (`candidatesPerMethod`), best 5 kept (`topK`). A new `HybridHit` record keeps the fused score and both original ranks (`null` when a method did not return the chunk), so Step 9 can show them. `RankFusion` is a pure static function (easy to test); `HybridSearcher` is a separate class holding the two indexes, so neither index knows about the other. Equal scores are ordered by document path, then chunk index. If one method returns nothing, the other list is used alone. No weights. `k` is not tuned yet: Step 10 compares k = 20, 60 and 100 | No package, no tuning needed, keeps both indexes unchanged, and keeps the ranks the Step 9 page needs; weighted score fusion would need weights that we cannot justify before Step 10 |
| Step 7 Save and update the index | Built in two parts. **7a:** one JSON file `data/index.json` (System.Text.Json, no package), vectors as number arrays, a `FormatVersion` number, written to a temporary file and then swapped in with `File.Move(overwrite)`, so a crash cannot damage the old file. It stores the settings fingerprint (embedding model, both prefixes, chunk size and overlap), a SHA-256 (Secure Hash Algorithm 256) hash of every document file, and every chunk with its vector. The BM25 index is NOT saved: it is rebuilt from the chunks in milliseconds. If the file is missing, damaged, has another format version or other settings, everything is rebuilt, with a message that says why. If saving fails, the index in memory is still used. **7b (changes the 7a rule "any change rebuilds everything"):** with the same settings, each document is handled alone: same path and hash means its saved chunks and vectors are reused, a new or changed document is chunked and embedded, a deleted document is dropped. Chunk order is always document order. The result is then wrapped in an immutable `IndexSnapshot` (chunks, vector index, BM25 index, hybrid searcher, version number). A `SnapshotHolder` keeps the current snapshot in one reference and swaps it in one step when a refresh has finished, so a search that started earlier keeps using the old snapshot. Only one refresh runs at a time (`SemaphoreSlim`), a failed refresh keeps the old snapshot, and a refresh that finds nothing changed keeps the same snapshot | The temporary file swap is the lesson of 7a, and plain JSON can be opened and read. In 7b only the changed documents go to Ollama. A snapshot is never changed after it is built, so a search never sees half old and half new data and needs no lock. One refresh at a time stops an older refresh from overwriting a newer one. SQLite would hide the swap and add a package |
| Step 8 Answer with citations | Hand-written, no package. **Refusal (A1):** the prompt tells the model to reply with one fixed sentence (`I could not find the answer in the documents.`) when the sources do not contain the answer; there is no minimum score gate (Step 10 will show if one is needed). If there are no sources at all, the model is not called and the same sentence is returned. **Citation check (B1):** `[n]` numbers are read from the answer (also `[1][2]` and `[1, 2]`) and compared with the number of sources. The answer text is never changed. The result is a status: `Refused`, `Cited` (all valid), `InvalidCitations` or `NoCitations`, plus the lists of valid and invalid numbers. **Prompt injection (C1):** each chunk is wrapped as `<source id="n" document="..." section="...">`, the rules say the content is data and never an instruction, and any `<source` or `</source` inside chunk text or attributes is neutralized so a document cannot close the tag. This reduces the risk but does not remove it. The whole reply is requested at once (`AskAsync`); streaming comes in Step 9. Tests use a fake chat model | Simple, needs only Ollama, keeps hit ranks for the Step 9 page, makes wrong citations visible and measurable in Step 10 instead of hiding them; a small 3B model may break the rules, which only Step 10 can show |
| Step 9 Web API and page | ASP.NET Core minimal API, no package. **Index (A1):** one `SnapshotHolder` for the whole app; one refresh when the server starts (if it fails, e.g. Ollama is off and something must be embedded, the server still starts and says the index is not ready), then a refresh on each `POST /api/ingest`. No folder watcher. **Streaming (B1):** the built-in .NET 10 Server-Sent Events (SSE) result. `POST /api/ask` searches first (so an Ollama problem is a normal error reply), then streams three kinds of event: `sources` (every hit with its vector and keyword rank), `token` (pieces of the answer), `done` (full answer and the citation check); an `error` event if the model fails mid-stream. The page reads the stream with `fetch`, because `EventSource` cannot send a POST. **Page (C1):** one `index.html` with plain JavaScript, no framework; model and document text is only ever set with `textContent`, never as HTML. **Tests (D1):** the rules are plain classes in Core (`UploadValidator`, `OriginCheck`, `OllamaHealth`, and `AnswerGenerator.StreamAsync`) and are unit tested; the endpoints are tried with `curl`; no extra test package. **Upload rules:** `.md`, `.txt`, `.docx` only, at most 2 MB, safe file name (no `/`, `\`, `..`, control characters, at most 100 characters), a `.docx` must start like a zip file, a `.md` or `.txt` must be valid UTF-8 text (checked on the first 512 bytes), a file with the same name replaces the old one. Upload does not change the index; `POST /api/ingest` does. **Added by me, not in the plan:** a POST with an `Origin` header from another site is refused, so a web page on another site cannot post files to the local server; and `AllowedHosts` is set to `localhost;127.0.0.1;[::1]`, so a request with another Host header is refused (a help against DNS rebinding, not tested against a real attack). The server listens on localhost only and has no login | Same Core code as the console app; the snapshot design from Step 7 now matters because ingest can run while questions are answered; SSE shows the answer as it is written and the ranks at once; plain text rendering is the defence against hidden HTML in documents. Limits: no login (do not expose it to the internet), the page and streaming need a real browser check by the user |
| Step 10 Measure quality | Hand-written, no package. **Questions (A1):** 16 questions in `eval/questions.json`, written by Claude after reading the documents and open to the user's edits: 4 that reuse the document's own wording, 5 that are rephrased in other words, 3 about error codes or exact identifiers, 4 that the documents cannot answer. Each answerable question has an `evidence` text; the right chunk is any chunk whose text contains it (case and spacing ignored), and its best rank counts. Each answerable question can also have `answerContains` words that the answer must contain (a weak check, it does not prove the answer is right). A check runs first and stops the run if an evidence text is in no chunk, so a changed document cannot silently break the test. **Measures (B1):** two commands. `evaluate-search` (vector, keyword and hybrid; hit rate at 1 and at 5; MRR over the top 20, not found counts 0; RRF `k` = 20, 60, 100; a breakdown by question type; it does not call the chat model, so it is light). `evaluate-answers` (whole pipeline, one question at a time: refused or not, citation check, `answerContains`, seconds per answer; options `--only q01,q02` and `--num-ctx`). Unanswerable questions are scored only by refusal. **Results (C1):** a table in the console and a JSON file in `eval/results/` that records the settings, so Step 11 can compare; README numbers may only come from these files | Search quality and answer quality are measured apart, so a bad number points at one part. The search run is quick and safe on an 8 GB laptop; the answer run is heavy and is started on purpose. Limits: 16 questions give a trend, not proof (one question is about 6 points of hit rate); if all three searches score 1.0 the test is too easy to tell them apart; refusals of a 3B model can change from run to run |
| Step 11 Libraries beside the hand-built version | **Scope (A1):** a new console project `src/LocalRag.Libs` with its own `Program.cs`; `Core` is not changed or removed. Replaced by libraries: the Ollama client and the two interfaces (Microsoft.Extensions.AI 11.1.0 through OllamaSharp 5.5.7, both stable), loading and chunking (Microsoft.Extensions.DataIngestion `11.1.0-preview.1.26607.12` with its Markdig reader and `HeaderChunker`; **preview only, there is no stable version**), vector storage and vector search (Microsoft.Extensions.VectorData.Abstractions 11.1.0 with an in-memory store). Kept by hand and reused from `Core` because no library covers them: BM25, RRF, the prompt, the citation check, the evaluation scores. Neither in-memory provider contains the VectorData hybrid interface (checked in the DLL text, not by running it), so hybrid stays hand-built. `.docx` is not read by any DataIngestion reader that needs no external tool (the other reader needs the MarkItDown tool), so the existing hand-written docx text extraction is wrapped as a small reader. Chunk size is in tokens in the library (about 300 tokens with 40 overlap, to match 1200 and 150 characters roughly); this is an approximation. **Store (B1):** `CommunityToolkit.VectorData.InMemory` 1.0.2 (stable, but from the .NET Community Toolkit, not Microsoft's own package); the Microsoft package is preview. **Run and compare (C1):** commands `index`, `ask`, `evaluate-search`, `evaluate-answers` in the new project, the same 16 questions and the same scores as Step 10 (no harder questions added), results saved in `eval/results/` with `libs` in the file name. The library version keeps everything in memory and builds the index on every run; it has no saved file and no snapshot, so it does not do the work of Step 7 | Keeps the hand-built version working as required, and gives the comparison asked for in Step 11. Limits: with an easy question set the two versions will probably score the same, so the difference to look at is code size, time, control and hidden behaviour, not quality; the token counts are not the tokens of the real models |

## How it works

Indexing, when documents change:

    file -> plain text -> chunks -> embeddings -> saved index

Asking, for every question:

    question -> embedding -> vector search  \
    question -> words     -> keyword search -> merge -> top 5 chunks -> prompt -> chat model -> answer with [1] [2]

## Project layout

    LocalRag.slnx
    documents/              files to search
    data/                   the generated index (in .gitignore)
    eval/questions.json     test questions with known answers
    src/LocalRag.Core/      loading, chunking, search, storage, prompts, Ollama client
    src/LocalRag.Api/       web API and the question page
    src/LocalRag.Eval/      console app that measures quality
    src/LocalRag.Libs/      added in Step 11: the same system built on Microsoft libraries
    tests/LocalRag.Tests/   xUnit tests

## Build steps

### Step 0: Setup
- Check the .NET 10 SDK (Software Development Kit) and Ollama are installed.
- Run `ollama pull llama3.2:3b` and `ollama pull nomic-embed-text`.
- Create the solution, projects, `.gitignore` and first commit.
- Done when: the solution builds and Ollama answers a test request.

### Step 1: Talk to Ollama
- Write a small client using `HttpClient`, behind two interfaces: `IEmbeddingModel` and `IChatModel`.
- Done when: a console test prints a vector and a chat reply.
- I should learn: what an embedding is, and why similar sentences get similar vectors.

### Step 2: Load documents
- Read `.md` and `.txt`. Read `.docx` by opening it as a zip and reading `word/document.xml`.
- Create 5 short sample documents: remote work, expenses, incident response, API guide, product questions.
- Done when: every sample file becomes plain text with its headings kept.

### Step 3: Chunking
- Split at headings first, then pack whole paragraphs up to about 1200 characters, with about 150 characters of overlap inside a section.
- Store the document title and heading path with each chunk, and include them in the text that is searched.
- Ignore `#` inside code blocks, since it is not a heading there.
- I should learn: why chunk size matters and what overlap protects against.

### Step 4: Vector search
- Normalize vectors to length 1, then compare with a dot product, which then equals cosine similarity.
- Compare against every chunk. This is exact and fast enough at this size.
- I should learn: when a vector database becomes worth it.

### Step 5: Keyword search
- Write BM25 by hand (k1 = 1.2, b = 0.75) with a simple tokenizer and stop words.
- Done when: searching for an error code finds the right chunk first.

### Step 6: Hybrid search
- Merge both lists with RRF (Reciprocal Rank Fusion): add `1 / (60 + rank)` for each list a chunk appears in.
- Take the top 20 from each method and keep the best 5.
- I should learn: why the raw scores of the two methods cannot simply be added.

### Step 7: Save and update the index
- Save to a temporary file, then swap it in, so a crash cannot damage the index.
- Use a file hash to skip unchanged files and remove deleted ones.
- Rebuild everything if the embedding model, prefix or chunk settings change.
- Use a read-only snapshot, so a search is never affected by indexing in the background.

### Step 8: Answer with citations
- Number the chunks in the prompt. Tell the model to use only those sources, cite them like [1], and say a fixed sentence when the answer is not there.
- Treat document text as data, not instructions, to reduce prompt injection (hidden commands inside a document).
- After the answer, check that every cited number really exists.

### Step 9: Web API and page
- Endpoints: `GET /api/status`, `GET /api/search`, `POST /api/ask`, `POST /api/documents`, `POST /api/ingest`.
- Stream the answer with SSE (Server-Sent Events).
- Build one simple HTML page that shows the answer, its sources, and each source's vector and keyword rank.
- Check upload names, types and sizes. Show document and model text as plain text, never as HTML.
- Show a helpful message when Ollama is off or a model is missing.

### Step 10: Measure quality
- Write about 15 questions, including 3 or 4 that the documents cannot answer.
- Give each answerable question a piece of evidence text that the right chunk must contain.
- Compare vector, keyword and hybrid search using hit rate at 5 (was the right chunk in the top 5?) and MRR (Mean Reciprocal Rank: how near the top was it?).
- Also check that it refuses the questions it cannot answer.
- Only put numbers in the README that came from a real run.

### Step 11: Replace the hand-built parts with Microsoft libraries, and compare
- Keep the hand-built version working. Build the library version beside it (a separate project or a switch in settings), so both can run on the same documents and questions.
- Replace these parts, one at a time:
  - Ollama client and the two interfaces: Microsoft.Extensions.AI (`IEmbeddingGenerator`, `IChatClient`).
  - Loading and chunking: Microsoft.Extensions.DataIngestion.
  - Storage and vector search: Microsoft.Extensions.VectorData (a vector store abstraction, with an in-memory or other connector).
- Check the current package names, versions and whether each is still in preview before starting. Show me the options first, as in every step. Do not guess APIs (Application Programming Interfaces) from memory; read the docs or the package.
- Keep what the libraries do not cover (BM25 keyword search, RRF merging, citation checks) unless a library really provides it. Say clearly what stayed hand-built and why.
- Compare the two versions with the Step 10 eval: hit rate at 5, MRR, refusal on unanswerable questions, indexing time, answer time, and lines of code. Run both on the same data.
- Also compare in words: what was easier, what was hidden, what I could no longer control (for example chunk boundaries, prefixes, scoring), and when I would pick each in a real job.
- Only put numbers in the README that came from a real run.
- I should learn: what an abstraction buys and costs, and why the by-hand version made the library version easy to judge.

### Step 12: Portfolio polish
- README with a diagram, screenshot, setup steps, real results (including the hand-built versus library comparison), design decisions and limitations.
- GitHub Actions to build and run tests on every push.

### Later ideas
PDF support, follow-up questions with chat history, a reranker, PostgreSQL with pgvector, an AWS (Amazon Web Services) Bedrock version.

## Technical notes

- Ollama runs at `http://localhost:11434`.
- Embeddings: `POST /api/embed` with `model` and `input` (a string or a list). The reply has `embeddings`, a list of vectors.
- Chat: `POST /api/chat` with `model`, `messages`, `stream` and `options`. When streaming, each line is one JSON object with `message.content`, and the last has `done: true`.
- Set `options.num_ctx` to 8192 so the prompt fits, and `temperature` to 0 for steadier answers.
- `nomic-embed-text` needs a prefix: `search_document: ` before each chunk and `search_query: ` before each question. Ollama does not add them, and search quality drops without them.
- Use a long `HttpClient` timeout. A first answer on a CPU can take minutes.
- Unit tests must not need Ollama. Use fake versions of the two interfaces.

## Start here

Read this file, tell me in a few sentences what we are building, then show me 2 or 3 options for Step 0 with a recommendation, and wait for my choice.
