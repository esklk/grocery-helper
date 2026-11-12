# Batch auto-categorization of new products

**Status:** Proposed

## Goal

When a newly saved dish contains products that do not yet have categories, ask the LLM once to categorize all of
them. If the batch response is complete and valid, save the categories without asking the user to approve each one,
then notify the chat. If the batch request or response is unusable, retain the current product-by-product category
flow.

## Current behavior

After ingredients are saved, `ConversationEngine` collects distinct products without a stored category. For each
pending product, `AskNextCategoryAsync` calls `SuggestCategoryAsync` and displays the category buttons, putting the
LLM suggestion first with a star. The user still chooses a category before the next product is shown.

## Proposed flow

1. Keep the existing filtering and deduplication: only uncategorized products from the saved dish are included, once
   each.
2. If there are no pending products, continue the current conversation flow without an LLM call.
3. Otherwise, make one batch categorization request with the complete product list and the current category order.
4. Validate the entire response before saving anything. A valid response must provide exactly one category for every
   input product, with no missing, duplicate, or unknown products, and every category must match one of the supplied
   category names. Match product names using the app's normalized product identity and resolve category names to
   the canonical spelling from the supplied list.
5. On a valid response, persist all mappings without approval. Send a chat message listing the products and their
   assigned categories, then continue the existing dish/session flow. Escape product and category text before
   inserting it into Telegram HTML.
6. If the request fails or the response cannot be parsed or validated, save no batch mappings and continue through
   the existing product-by-product category buttons. This includes timeout, HTTP error, empty response, malformed
   output, and incomplete or invalid mappings.

The batch request should ask for structured JSON, for example:

```json
{
  "categories": [
    { "product": "Авокадо", "category": "Овощи" },
    { "product": "Молоко", "category": "Молочка" }
  ]
}
```

The prompt must include every product and the exact current category list. The response is accepted only when its
product/category pairs pass the all-or-nothing validation above. Do not rely on a model-generated confidence score.

## Persistence and fallback

Validate all mappings before writing any. Prefer applying the batch in one storage transaction so a storage error
cannot leave a partly categorized batch. A persistence error is an application failure, not an LLM fallback case;
surface it through the existing error handling rather than reporting success.

On LLM failure, preserve `PendingProducts` and use the existing `AskNextCategoryAsync` path unchanged. That path
continues to show the user's category buttons and may still place its per-product LLM suggestion first.

## User experience

- **Batch succeeds:** no approval buttons; send a concise confirmation that the missing products were categorized.
  Include product/category pairs so the automatic changes are visible.
- **Batch fails:** ask about products individually using the current flow.
- **Already categorized products:** do not include or overwrite them.

## Acceptance criteria

- A dish with multiple uncategorized products produces one batch categorization request, not one request per
  product.
- A complete valid response stores each mapping, sends one confirmation, and advances the conversation without
  asking for category approval.
- A null, timed-out, empty, malformed, incomplete, duplicate, extra-product, or unknown-category response writes no
  mappings from that batch and falls back to the existing per-product flow.
- Products already categorized before the batch are not sent to the LLM or overwritten.
- An empty pending-product list causes no batch request and retains existing behavior.
- Batch prompt and response handling use the current category order and canonical category names.
