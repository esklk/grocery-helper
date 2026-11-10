# Free hosted LLM for Grocery Helper

Supersedes the untracked draft `2026-11-10-ollama-vm.md` (on-demand Ollama VM, about $8/month plus networking,
identity and power-control work). That approach is dropped.

## Status

Proposed. Nothing is provisioned. Decisions confirmed by the owner:

- Lowest possible cost is the priority; Azure OpenAI is not available (free-tier account, no quota).
- Sending dish names and product names to a third-party hosted provider's free tier is acceptable.
- Self-hosting was only ever about cost, so the VM is dropped.

## What the app actually needs

Verified in code (`src/GroceryHelper`):

- The LLM is called in exactly two places, `ConversationEngine.cs`:
  - `BeginNewDishAsync` runs `SuggestIngredientsAsync` once per new dish.
  - `AskNextCategoryAsync` runs `SuggestCategoryAsync` once per new product.
- Known dishes and the shopping-list calculation never call it. Expected volume is a handful of calls per week,
  with no concurrency.
- The payload is a dish or product name plus a short Russian system prompt. No user IDs or personal data are sent.
- `OpenAiCompatibleLlmClient` speaks the standard chat-completions protocol. URL, key, model and header name are
  configuration (`Llm__Url`, `Llm__ApiKey`, `Llm__Model`, `Llm__ApiKeyHeader`). Any compatible provider works
  without code changes.
- Failure is already handled. Timeout (20 s), HTTP error or unparsable output returns `null`, and the bot asks the
  user to type ingredients manually (`"Подсказка недоступна"`). An outage costs convenience only.
- Gap: `Program.cs` uses `NullLlmClient` unless both `Llm:Url` and `Llm:ApiKey` are set. This is fine for hosted
  providers, which all need a key.
- Gap: `infra/azure/main.bicep` has no `Llm__*` environment variables or secrets, so the deployed app can never
  enable the LLM. `deploy.sh` also needs to preserve them (see Step 3).

## Recommendation

Use a hosted provider's free tier through its OpenAI-compatible endpoint. Cost is $0/month, there is no VM,
VNet, managed identity or power commands, and the only code or infra change is wiring config and a secret.

### Candidate providers (all OpenAI-compatible, free tier, no card needed at time of research)

| Provider | Endpoint (`Llm__Url`) | Auth header | Notes |
| --- | --- | --- | --- |
| Groq | `https://api.groq.com/openai/v1/chat/completions` | `Authorization` (Bearer) | Fast. Third-party sources list about 14,400 requests/day for `llama-3.1-8b-instant`. Unverified: Groq's own docs page did not show it. |
| Google Gemini | `https://generativelanguage.googleapis.com/v1beta/openai/chat/completions` | `Authorization` (Bearer) | Endpoint and auth confirmed in Google's docs. Free-tier numbers are only visible in the AI Studio console. Choose a current Flash/Flash-Lite model. |
| OpenRouter (`:free` models) | `https://openrouter.ai/api/v1/chat/completions` | `Authorization` (Bearer) | Free models change and are rate-limited. Use only as a fallback. |

Free-tier quotas, model names and terms change often. Re-check the provider console on the day of implementation and
do not rely on the figures above. Russian quality matters more than speed here: Gemini Flash models are usually
stronger in Russian than 8B Llama models, so test both.

Primary: pick the provider that passes the quality check in Step 1. Fallback: switching is an environment-variable
change only, so no code is needed to swap providers.

## Implementation steps

1. **Quality check (local, no app code; designed to be run by an agent).** See the
   [Quality check runbook](#quality-check-runbook) below. Output: a results table and a chosen provider and model.
2. **Keep the API key.** The key created in the runbook is reused here. Store it in a password manager. Never
   commit it. It goes only into the Container App secret.
3. **Wire config into Azure (`infra/azure`).**
   - `main.bicep`: add secure params `llmUrl`, `llmApiKey`, `llmModel`. Follow the existing
     `telegramToken` / `enrollmentPin` pattern: conditionally add an `llm-api-key` secret and `Llm__*` env entries
     when the values are non-empty.
   - Same warning as the Telegram params: any later Bicep deployment must pass the key or the app loses the secret.
     Document this in the param description.
   - `README.md` (Azure section): add an `az containerapp secret set` example for the LLM key, matching the
     existing Telegram example.
4. **Small hardening (optional, low risk).** Log once at startup whether the LLM is enabled (`NullLlmClient` vs
   real) without logging any key, so a misconfigured secret is obvious. Today it fails silently into
   "Подсказка недоступна".
5. **Deploy and verify.** Start a new dish in Telegram and confirm a draft appears. Then temporarily set a wrong
   key, confirm the manual-entry fallback message appears and the bot still works, then restore the key.

## Cost

| Resource | Cost |
| --- | --- |
| Hosted free-tier LLM | $0 |
| Additional Azure resources | $0 (no VM, disk, IP, VNet or identity) |

Risks and mitigations:

- Free tier is withdrawn or tightened: the bot degrades to manual entry (already handled). Switch provider by
  changing `Llm__Url`, `Llm__ApiKey` and `Llm__Model`.
- Provider reads or trains on free-tier prompts: only dish and product names are sent. Re-read the provider's
  data-use terms before choosing.
- Key leakage: the key lives only as a Container Apps secret, not in source or `appsettings.json`.

## Acceptance criteria

- With a valid key, a new dish gets an ingredient draft in the expected format, and a new product gets a suggested
  category (⭐ button).
- With the key missing or invalid, or the provider down, the bot behaves as it does today: manual entry, no crash.
- No API key or URL secret is stored in source, Bicep defaults or logs.
- The deployed Azure bill for this feature is $0.

## Out of scope

- Self-hosted models (Ollama, VM, ACI), Azure OpenAI, and Telegram power commands. Revisit only if a hosted free
  tier stops being viable.

## Open questions

- None blocking. Choose the provider after the Step 1 quality check.

## Quality check runbook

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
     [Appendix: sample inputs](#appendix-sample-inputs). They are raw weekly-plan text, so normalize them the way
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

## Appendix: sample inputs

Raw text exactly as supplied by the owner, including meal headers, numbering, `х N` multipliers, typos
(«Лолось», «Шнитке») and quantity notes. Normalize per Runbook Step 2. These are test data only.

### Sample dishes (two weekly plans)

Plan A:

```text
Завтрак
1. Бутерброд с авокадо и солёным лососем х3
2. Гранола с молоком/греческим йогуртом х2
3. Хот дог х2

Обед
1. Гречка с мексиканской смесью и колбасками х3
2. Карбонара х2
3. Рис с рыбой (палтус?) х2

Ужин
1. Онигири с запеченым лососем х2
2. Бурито с тунцом х2
3. Сырники с маскарпоне и джемом х3
```

Plan B:

```text
Гранола с молоком х2
Тост с тунцом из Джо х2
Скрэмбл с беконом и чесночным хлебом х3

Обед 
Бифстроганов с пюре и паэлья с курицей х3
Колбаски с гречкой и салатом Х2
Паста с мидиями Х2

Ужин 
Ленивые вареники х2
Цезарь сэндвичХ2
Пирог со шпинатом и лососем / мясной Х3
```

### Sample products (two shopping lists)

List A:

```text
Авокадо 
Колбаска
Творожный сыр
Творог 
Маскарпоне 
Тесто для пиццы готовое 
Томатная паста 
Черри 
Базилик 
Прошутто 
Колбаски 
Помидоры 
Огурцы 
Сметана
Картошка 
Груши 3
Яблоки 3
Бананы 
Ананас 
Печенье детское
Кукурузные палочки 
Малина
Абрикосы
Сок штуки 6
Б/а вино штуки 6
Виноград 
Кексик или маффин
Кефир 
Яблоки на шарлотку 
Манка 
Овсянка
```

List B:

```text
Гранола 
Молоко 2
Хлеб ржаной 
Тунец в собственном х2
Майонез 
Лимон 
Маринованные огурцы 
Лук шалот 
Авокадо 2
Песто
Яйца 
Сыр 
Бекон 
Перец 2
Чесночный хлеб х3
Говядина 
Картошка 
Шампиньоны 
Лук 4
Сливки х3
Курица бедро 
Мексиканская смесь 
Рис 
Колбаски 
Гречка
Помидор 5
Огурец 2
Паста 
Мидии 
Чеснок 
Петрушка 
Пармезан
Манго 2 
Бананчики 
Кондиционер 
Капсулы
Творог
Джем 
Сметана 
 Куриная грудка (1 шт.)
 Луковый порошок (1 ст. л. и 1 ч. л.)
 Копченая паприка (1 ст. л. и 1 ч. л.)
 Хлебные крошки (2 стакана)
 Петрушка (1 ст. л. для крошек и 1 ст. л. свежей для соуса)
 Лимон (для 1 ст. л. сока и 2 ст. л. цедры)
Цезарь приправа 
 Сыр Пармезан (1/3 стакана и дополнительно для подачи)
 Салат-латук (2 стакана)
 Хлеб (3 буханки)
 Сливочное масло (3 ст. л.)
Тесто для пирога х2
Лолось 
Шнитке 
Фарш маленький 
Морковь
Зелень 
Что то сладенькое
```

### Notes for the agent and the human

- The category test receives a product name only. Strip quantities and units the way `IngredientTextParser` would
  (for example «Груши 3» becomes «Груши», «Петрушка (1 ст. л. ...)» becomes «Петрушка»). Compare the parser's output,
  not guesses.
- Edge cases to expect in scoring, and to mark ambiguous in `products_expected.tsv`, not to count as model errors:
  non-food items («Кондиционер», «Капсулы»), vague entries («Что то сладенькое», «Зелень»), a likely typo
  («Шнитке», «Лолось» probably means «Лосось»), «Б/а вино», and «Кексик или маффин». The model's handling of the
  clear typos is still worth reporting separately, because the real app receives them.
- Duplicates across lists («Авокадо», «Творог», «Сметана», «Картошка», «Колбаски») are tested once after
  normalization.
- Unit and category ground truth are the human's call (Runbook Step 2). Do not infer categories for the human.
