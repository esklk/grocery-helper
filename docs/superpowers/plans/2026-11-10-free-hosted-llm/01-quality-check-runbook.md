# Quality check runbook

Goal: choose the provider and model by testing candidates against the app's real prompts. The agent works in a
scratch directory outside the repo, so nothing is committed and no key can leak into Git.

### Inputs the human provides first (the agent must stop and ask if any is missing)

1. API keys, exported as environment variables in the shell the agent runs in. Do not paste keys into chat:
   `GROQ_API_KEY`, `GEMINI_API_KEY`, optionally `OPENROUTER_API_KEY`. Keys are created in each provider console
   (Groq: console.groq.com; Gemini: aistudio.google.com; OpenRouter: openrouter.ai). Test at least two providers.
2. 15 to 20 real dishes you actually cook and 20 to 30 real products you buy, one per line, in
   `$WORK/dishes.txt` and `$WORK/products.txt` (the agent proposes defaults if you have none, see Step 2).
3. Which model names to test. If not given, the agent reads each provider's current model list from the provider
   console or `GET /models`, and picks one small and one larger model per provider. The agent must not guess model
   names from memory.

### Agent rules

- Never print, log or echo a key. Reference keys only as `$VAR` inside the scripts. Redact `Authorization` headers
  from any saved output.
- Do not modify the repository. Work only in `WORK=$(mktemp -d)` (or `$CLAUDE_JOB_DIR/tmp` in a background job).
- Respect rate limits: sleep 2 s between calls, and on HTTP 429 wait for `Retry-After` (or 20 s) and retry up to
  3 times. Record 429s in the results. Total calls stay under 300.
- The provider terms and quotas must be read from the provider console, not from memory. If a quota is
  unreadable, say so in the report.

### Steps

1. **Extract the exact prompts and categories from the repo (read-only).**
   - From `src/GroceryHelper/Llm/OpenAiCompatibleLlmClient.cs`: the `IngredientsPrompt` constant, and the category
     system prompt: `"Выбери для продукта ровно одну категорию магазина из списка и ответь только её названием.
     Категории: " + string.Join("; ", categories) + "."`. Request settings: `temperature` 0.2, roles `system` and
     `user`, and the user message is the bare dish or product name.
   - From `src/GroceryHelper/Data/DefaultCategories.cs`: the ordered category list. Save it as `$WORK/categories.txt`,
     one per line.
   - Copy the prompt text verbatim into `$WORK/prompt_ingredients.txt`. Do not paraphrase.
2. **Prepare the test sets.**
   - Build `dishes.txt` and `products.txt` from the real samples in
     `samples/` (see `samples/README.md`). They are raw weekly-plan text, so normalize them the way
     the app does before testing (read `Core/ListParser.cs` and `Core/IngredientTextParser.cs` and mirror their
     rules): drop meal headers (Завтрак, Обед, Ужин), numbering and the `х N` / `Х N` multiplier, trim whitespace,
     deduplicate case-insensitively, and keep one dish or product per line. Where a line holds two dishes or
     alternatives (for example «Бифстроганов с пюре и паэлья с курицей», «Гранола с молоком/греческим йогуртом»),
     test it as the app would receive it (the whole line) and do not split it. Keep misspellings, trailing
     question marks and quantity suffixes as they appear in the appendix, since they reflect real input. Show the
     normalized files to the human before running.
   - For the products, the human or agent fills `$WORK/products_expected.tsv` as `product<TAB>expected category`,
     using only names from `categories.txt`. Mark ambiguous products in a third column and exclude them from the
     accuracy score. The human must confirm this file, because it is the ground truth.
3. **Write `$WORK/run.sh`** (bash + `curl` + `jq`, check both exist, otherwise ask to install `jq`). For each
   `(provider, model)` pair from a config file `$WORK/candidates.tsv` with columns
   `name<TAB>url<TAB>keyvar<TAB>model`:
   - URLs: Groq `https://api.groq.com/openai/v1/chat/completions`; Gemini
     `https://generativelanguage.googleapis.com/v1beta/openai/chat/completions`; OpenRouter
     `https://openrouter.ai/api/v1/chat/completions`. Auth is `Authorization: Bearer ${!keyvar}` for all three.
   - Build the request body with `jq -n --arg` (never string concatenation), sending
     `{"model": ..., "messages": [system, user], "temperature": 0.2}`.
   - Per call, record: provider, model, kind (`ingredients` or `category`), input, HTTP status, wall-clock latency in
     ms (`curl -w '%{time_total}'`), and `.choices[0].message.content`. Append one JSON object per line to
     `$WORK/results.jsonl`. Keep raw bodies for failures only, with headers stripped.
   - Run every dish through the ingredients prompt and every product through the category prompt, for each
     candidate. Run each input once. Also run the first 3 dishes 3 times more to see output variability.
4. **Score automatically** (`$WORK/score.sh` or Python via `python3 -I`):
   - **Format validity (ingredients).** A response line is valid if, after trimming bullets, numbering and
     markdown fences, it matches one of: `^[А-Яа-яЁё][А-Яа-яЁё \-]+$`, `^<name> \d+$`, or
     `^<name> \d+ ?(г|мл)$` (the same shapes the app's `IngredientTextParser` accepts). Report the percentage of valid
     lines per dish and the percentage of dishes with at least 4 and at most 12 lines (the prompt allows 12).
     Also count responses containing Latin letters, intro sentences ("Вот список") or English words.
   - **Category accuracy.** Apply the app's logic: lowercase the answer and pick the longest category contained in
     it (`LlmResponseParser.PickCategory`). Count a hit when it equals the expected category. Report accuracy
     excluding ambiguous items, and the count of answers that matched no category at all.
   - **Latency.** p50, p95 and max in seconds, per provider and model, separately for ingredients and category.
   - **Reliability.** Number of non-200 responses, 429s, timeouts and empty bodies.
   - **Sanity of quantities (manual).** Dump 5 random ingredient responses next to the dish name for human review
     (per-serving quantities that make sense, e.g. not 500 г of salt).
5. **Apply the pass criteria** to each candidate:

   | Metric | Pass | Fail |
   | --- | --- | --- |
   | Valid ingredient lines | at least 95% | below 85% |
   | Dishes with 4 to 12 lines | at least 90% | below 75% |
   | Category accuracy | at least 80% | below 65% |
   | Answers matching no category | at most 5% | above 15% |
   | Latency p95 | at most 8 s | above 15 s (the app times out at 20 s) |
   | Non-200 / timeouts | 0 in normal runs | more than 5% |

   Between pass and fail is "marginal": acceptable only if no passing candidate exists. Prefer the passing
   candidate with the best category accuracy, then lowest p95. If two are close, prefer the one with the larger
   documented free quota.
6. **Check the free-tier terms (read-only).** For the winner, open its console limits page (and the provider's data
   usage policy). Record: requests per minute and day, tokens per minute and day, whether a card is required, and
   whether free-tier prompts may be used for training. If a quota is below about 50 requests/day, or the terms
   disallow your use, reject the candidate even if it scored well.
7. **Report back** (in the chat, not committed), containing: a table per candidate with all metrics from step 4,
   the pass/marginal/fail verdict per metric, the 5 sample ingredient responses, the recommended primary and fallback
   (provider, URL, model, header), the free-tier limits and any data-use caveats, and the exact values to use for
   `Llm__Url`, `Llm__Model` and `Llm__ApiKeyHeader` (`Authorization`). Never include a key in the report.
8. **Clean up.** Delete `$WORK` (it contains inputs and raw outputs) after the human has read the report. Keep the
   key in the password manager only.

### Optional: end-to-end check against the real app

After choosing, run the app locally with `Llm__Url`, `Llm__ApiKey` and `Llm__Model` set as environment variables
(plus `Telegram__Token` and `Telegram__EnrollmentPin` from a test bot) and add a new dish in Telegram. This confirms
the real client, parser and timeout behave with the chosen provider. It is also the only check that exercises
`LlmResponseParser` on real output. A human must do this step because it needs the Telegram account.
