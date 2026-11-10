# Interactive shopping checklist

## Goal

Make the final Telegram shopping list easier to use in-store: omit section headings and
let the user mark products as collected.

## Proposed user experience

- Keep the existing category-based shopping order, but do not print category names or the
  “Количество не указано” heading.
- Show each product with its existing amount and source details. Products without a
  quantity retain their source list.
- Render each product as an inline keyboard row with an unchecked box, for example:

  ```text
  ⏹ Картошка х2 + 500 г + ещё в: суп
  ⏹ Молоко 0,5 л
  ⏹ Чеснок (борщ х2)
  ```

- Tapping a product changes its button to `✅`; tapping it again unchecks it. The list
  remains visible while shopping.
- Checked products move to the bottom of the checklist. Within both the unchecked and
  checked groups, retain the existing category order and product ordering. Unchecking a
  product returns it to its original position in the unchecked, category-ordered group.
- Split long lists into multiple messages/pages, each with a manageable number of product
  buttons. An empty list remains `Список пуст.`.
- Store the active checklist and checked item states in SQLite, so ticks survive a process
  restart. Starting a new grocery list replaces the active checklist; buttons from an old
  list become stale and cannot change the new one.
- On every toggle, refresh the inline keyboards for all pages so an item moved to the
  checked group appears at the bottom, including when it crosses a page boundary. Keep
  message IDs and stable item IDs with the checklist so callbacks from any page can
  reconstruct the current ordering.

## Implementation outline

1. Change the formatter to produce a flat, ordered sequence of display-ready products with
   no section labels.
2. Extend the messenger abstraction to send inline button lists, return Telegram message
   IDs, and edit reply markup after a tap.
3. Pass callback message IDs through the controller and route checklist callbacks separately
   from conversation and command callbacks.
4. Add a versioned SQLite migration and storage methods for one active checklist per chat,
   including a unique list token, stable item IDs, checked states, and page message IDs.
   Use compact callback data containing the token and item ID, and reject stale tokens.
5. Add tests for heading-free output, button labels and toggling, checked-item ordering,
   moves across page boundaries, stale callbacks, and persistence across a restart.

## Design note

Static `⏹` characters in message text are easy to print but are not interactive in Telegram.
Inline keyboard buttons can be tapped and toggled, which matches the requested behavior.
They require more implementation work and must be paginated to keep the keyboard usable.
