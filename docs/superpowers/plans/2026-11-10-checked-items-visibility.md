# Hide checked shopping-list items

## Goal

Keep collected products out of the active checklist by default, while allowing the user
to reveal and hide them on demand.

## Proposed user experience

- Initially show only unchecked products, using `⏹`.
- Add one visibility button to the first checklist message:
  - `Показать отмеченные` while checked products are hidden.
  - `Скрыть отмеченные` while they are shown.
- Showing checked products displays them after unchecked products, with the existing
  category and item ordering. Checked products continue to use `✅`.
- Hiding checked products removes their buttons from the visible checklist but preserves
  their checked state. Toggling visibility does not check or uncheck any item.
- Keep the visibility button available even when every product is checked and hidden.
- The visibility setting and checked states survive a process restart.

## Pagination and callbacks

- The 20-item page size applies to visible product buttons; the visibility button does not
  count as a product.
- Keep at least the first checklist message for the visibility control. Delete surplus
  pages when hiding items reduces the page count, and create pages as needed when showing
  them again. If Telegram refuses to delete an old page, remove its buttons and leave a
  minimal “Продолжение списка” label.
- Refresh page labels, keyboards, and message IDs whenever the visible item ordering or
  page count changes. Ignore callbacks for items that are no longer visible on that page.
- Persist the visibility state with the active checklist so callbacks from any page use
  the same global setting.

## Implementation outline

1. Add a `ShowCheckedItems` state to the persisted checklist, defaulting to `false`.
2. Derive displayed products from the visibility state before splitting them into pages.
3. Add a visibility callback and place its button only on the first checklist message.
4. Reconcile Telegram checklist messages when visibility changes: edit retained pages,
   delete excess pages, and send any additional pages required.
5. Validate page membership against visible items and test hide/show, all-items-checked,
   pagination changes, callback validation, and persistence across restart.
