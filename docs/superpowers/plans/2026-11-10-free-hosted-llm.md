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

1. **Quality check (about 30 minutes, local, no code).** Using `curl`, send 10 to 15 real dishes and products from
   your own lists (for example «борщ», «плов», «сметана») through each candidate using the exact system prompts in
   `OpenAiCompatibleLlmClient.cs`. Pass criteria: ingredients come back in the expected `Название` /
   `Название N` / `Название N г` format, categories match one of `DefaultCategories`, and latency is well under the
   20 s timeout. Pick the provider and model.
2. **Create the API key.** Store it in a password manager. Never commit it. It goes only into the Container App
   secret.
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
