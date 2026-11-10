# Rename dishes and promote aliases

## Goal

Allow changing a dish's primary name from its detail view while preserving all previous
names as aliases. Ingredient editing and deletion remain separate actions.

## Proposed user experience

- Add a `✏️ Изменить название` button alongside `Править` and `Удалить` on the dish
  detail message.
- Tapping it opens a rename prompt with one button per existing alias and a
  `Ввести новое название` button.
- Selecting an alias promotes it to the primary name immediately. The old primary name
  and every other alias remain associated with the dish.
- Choosing `Ввести новое название` prompts for text. The entered name becomes primary;
  the old primary and all existing aliases remain aliases.
- After a successful rename, show the updated dish detail. `/cancel` aborts without
  changing the dish.

## Name and alias rules

- Compare names using `TextNormalizer.Normalize`, matching the existing uniqueness rules.
- A name already assigned to the same dish is eligible for promotion.
- A name assigned to another dish is rejected with a clear message; keep the rename flow
  active so the user can try again.
- Reject empty or whitespace-only names and leave the dish unchanged.
- Renaming must not modify ingredients.
- If a dish has no aliases, still offer `Ввести новое название`; do not render an empty
  alias-choice keyboard.

## Storage design

`dish_names` currently stores only normalized `name_key` values, so alias spelling and
capitalization cannot be shown faithfully. Add a new migration that adds a display-name
column, backfills primary rows from `dishes.name`, and backfills existing aliases from
their normalized keys. Append the migration; do not edit released migration scripts.
Update `SaveDish` and `AddSynonym` to maintain the display value for new and edited names.

Add storage operations to list a dish's aliases with display names and to rename a dish
transactionally. The rename operation should:

1. Validate that the requested normalized key is unused or already belongs to this dish.
2. Set the current primary row to an alias.
3. Promote the selected alias, or insert the new name, as primary.
4. Update `dishes.name` and the display value for the promoted primary.
5. Commit all changes atomically without touching `ingredients`.

When an existing alias is promoted, retain its display spelling. For legacy aliases,
the migration can only recover the normalized spelling already stored.

## Conversation and callback flow

- Route the new detail-view button through `CommandHandler` and load the dish before
  starting the flow; report a missing dish rather than saving a stale selection.
- Store the target dish ID and rename phase in `Session`, so the flow survives process
  restarts and `/cancel` works consistently.
- Use compact callback data containing the dish ID and alias identifier/index. Validate
  each callback against the active session and the dish's current aliases before applying
  it; stale callbacks must not rename another dish.
- Keep custom-name input in the conversation engine (or a shared rename handler) and
  reuse the same storage operation as alias promotion.
- On validation or uniqueness errors, explain the reason and keep the active rename
  prompt available for retry. On success, clear the session and show the renamed detail.

## Implementation outline

1. Add the display-name migration and focused `IGroceryStore`/SQLite methods for listing
   aliases and atomically renaming a dish.
2. Add a rename session state and the detail-view button, alias-choice keyboard, and
   custom-name prompt.
3. Handle alias callbacks, text input, `/cancel`, stale callbacks, empty input, and
   cross-dish name conflicts.
4. Refresh the dish detail after success without changing its ingredients.
5. Test alias listing/display, promoting an alias, entering a new name, preservation of
   old names and ingredients, conflicts with another dish, invalid input, cancellation,
   stale callbacks, restart persistence, and migration/backfill behavior.
