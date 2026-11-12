# Copyable shopping list

## Context

The current shopping list is sent as an interactive Telegram checklist: every product is
an inline button, and checked items can be hidden or shown. This is inconvenient when
shopping from a phone: long product names are hard to read on buttons, and the button
animations add friction.

## Goal

Make the default result easy to copy into a notes app, while preserving the existing
interactive checklist as an optional mode.

## Proposed user experience

- After a shopping list is ready, send the complete list in a Telegram code block.
  Telegram's code-block UI provides a built-in copy action; exceptionally long lists may
  span multiple messages.
- Put one product on each line, in the existing shopping/category order, without category
  headings. Prefix each line with an unchecked box:

  ```text
  Картошка х2 + 500 г + ещё в: суп
  Молоко 0,5 л
  Чеснок (борщ х2)
  ```

- Preserve the current product text, quantities, units, and source details. Do not prefix
  the lines with checkbox symbols.
- Add one inline button below the message: **Открыть список с отметками**.
- Tapping it opens the existing interactive checklist, with its current pagination,
  checked-item behavior, and visibility control. Delete the copyable message(s) after
  opening the interactive mode.
- The interactive checklist is created from the same saved list as the copyable message,
  so checked states and ordering are consistent between the two representations.
- If the shopping list is empty, send `Список пуст.` and do not show the mode button.

## Active-list behavior

- Generating a new shopping list replaces the active checklist, as it does today.
- The button on an older copyable message must not open or modify the newer list; reject
  stale callbacks using the active checklist token.
- Opening the interactive mode more than once should not create duplicate sets of
  checklist pages. Reuse/update the existing pages or report that the mode is already
  open.
- Existing checked states, page ordering, and show/hide setting continue to be persisted
  across process restarts.

## Telegram message-size limit

Telegram limits text messages to 4096 characters. Keep each code block below a
conservative 3500-character limit and split only between complete product lines if
needed. Put the mode button below the final part. In this exceptional case the user copies
each part separately; Telegram cannot provide one copy action spanning multiple messages.

## Acceptance criteria

1. A non-empty list is sent as one or more code blocks with one product per line and no
   checkbox symbols; the usual list fits in one message.
2. The copied text contains the full product display text and keeps the existing item
   order, with no category headings.
3. The message has one button that opens the existing interactive checklist.
4. Opening the interactive mode preserves existing checked-state, pagination, and
   visibility behavior and does not create duplicate pages on repeated taps.
5. A callback from an older list cannot open or change the current checklist.
6. An empty list still produces `Список пуст.` without an interactive-mode button.
7. Tests cover code-block formatting/escaping, removal of copy messages on opening,
   stale callbacks, and reopening the interactive mode.

## Implementation outline

1. Add a formatter for the plain-text product lines, reusing the existing display text
   and item ordering.
2. At the end of list generation, persist the checklist and send the code-block message
   with an inline button carrying the active list token instead of immediately sending
   checklist pages.
3. Handle the new callback by rendering the saved checklist through the existing
   interactive-list flow. Ensure repeated callbacks do not create duplicate pages.
4. Delete the copyable message(s) when opening the checklist, and preserve current
   callback validation and persistence for item toggles and visibility.
5. Add focused formatter and conversation tests, including the empty-list and stale-token
   cases.
