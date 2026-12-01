# Refactor conversation flows: DRY mechanics and single responsibilities

## Goal

Make the Telegram conversation code easier to extend without changing user-visible
behaviour. Reduce duplicated dish/product administration mechanics, split large classes
by responsibility, and make persisted interaction state explicit and safe.

This is an incremental refactor, not a generic CRUD framework. Dishes and products share
navigation, validation, and confirmation mechanics, but their domain behaviour remains
different:

- dishes have ingredients and aliases;
- products have categories and renaming propagates to ingredients.

## Current observations

`CommandHandler` currently owns command parsing, callback routing, category ordering,
paged list rendering, dish administration, product administration, and presentation
helpers. It has two similar list/detail/rename/delete workflows.

`ConversationEngine` owns meal-plan orchestration, LLM calls, category assignment, and
the entire persisted and paginated shopping-checklist lifecycle.

`Session` combines independent states for planning, category picking, dish editing,
dish renaming, product renaming, and list pagination. Some admin operations create a new
session object, which can discard unrelated in-progress state.

`IGroceryStore` combines domain repositories with settings, authorization, update
idempotency, session/checklist persistence, and database backup.

The existing list code also loads a maximum of 30 items in the repository while the UI
uses 20-item pages. A result after the first 30 cannot be reached even though pagination
is shown.

## Constraints

- Preserve all existing callback prefixes and user-facing Russian text initially.
- Preserve callback stale-state validation and restart persistence.
- Do not change released migration scripts.
- Keep the SQLite connection and transaction behaviour intact while splitting consumer
  interfaces.
- Keep every refactoring step buildable and covered by focused tests before proceeding.

## Target shape

```text
BotController
├── CommandRouter                 command text and callback-prefix dispatch only
├── AdminListPresenter            typed paged list rendering and page validation
├── DishAdminFlow                 dish view/edit/rename/delete orchestration
├── ProductAdminFlow              product view/category/rename/delete orchestration
├── CategoryOrderFlow             category-order screen and movement
└── MealPlanningFlow
    ├── CategoryAssignmentFlow
    └── ShoppingChecklistService
        └── ShoppingChecklistRenderer

SqliteGroceryStore implements small consumer-facing repository interfaces.
```

The target is intentionally composition-oriented. Shared helpers should own only common
mechanics; each flow continues to own its domain-specific messages and mutations.

## Implementation plan

## Confirmed implementation decisions

- **Concurrency:** use a single active modal flow. Starting dish or product administration while a
  planning, dish-edit, category, dish-rename, or product-rename flow is active must reject the
  operation and preserve the active state. The user-facing rejection will instruct them to
  finish or cancel the active flow first, for example:
  `Сначала завершите текущее действие или отмените его командой /cancel.` `/cancel`
  remains the global way to clear it.
- **Text routing:** use phase-first dispatch. `TryHandleTextAsync` on each extracted flow will
  handle text for the concern it owns, and unmatched text will continue to meal planning.
  `BotController` should not contain resource-specific or state-field branching.
- **Legacy callback:** do not generate or implement `rnew:*`. Remove its switch-case handling
  unless a callback is already in flight; old or forged `rnew:*` callbacks should behave as stale
  callbacks.
- **Persisted state:** no backwards-compatibility migration is required for active session JSON.
  Existing sessions may be safely cleared on the next load or when the session envelope changes.
  This is acceptable with the small, restartable user base.
- **Characterization placement:** add stale list-page, >30-result, and cross-flow state-survival
  tests in implementation slice 1, before moving the admin flows.

### 1. Lock down current behaviour and add characterization tests

Before moving code, add tests for the cases that cross the proposed boundaries:

1. A dish and product list render their own labels, callback prefix, page navigation, and
   empty result response.
2. Stale list-page callbacks are rejected after a new list is opened.
3. Dish/product detail, delete confirmation, rename validation, and missing-entity paths
   remain distinct.
4. Starting an admin operation while planning or editing does not silently erase the
   active plan/edit state. Reject conflicting dish/product operations with a clear
   Russian message that tells the user to complete or cancel the active flow, and verify
   the original session is unchanged.
5. Checklist toggling, visibility, paging, and restart persistence remain unchanged.

Add a command-handler test with 31 matching dishes and 31 matching products, verifying
that the UI reaches the final record. Add stale-callback tests for both list kinds and
cross-flow tests covering `/dishes` and `/products` starts while planning/editing is active.

Use the existing `FakeMessenger` and in-memory SQLite tests. These tests should assert
observable messages, callback data, store mutations, and stored-state survival—not private
method calls.

### 2. Extract routing, then administration flows in separate review units

Introduce a thin `CommandRouter` (or reduce `CommandHandler` to this role) responsible
only for:

1. parsing `/command` and its argument;
2. removing an optional `@bot` suffix;
3. dispatching command names and callback prefixes to injected flow handlers;
4. retaining top-level commands such as `/help`, `/cancel`, `/backup`, and `/portions`
   until their own small handlers are extracted.

The router extraction is one review unit and must not also move flow implementations.
After it lands, extract each of these as a separate review unit without changing callback
data:

- `CategoryOrderFlow`: `/categories`, `cu:*`, and category-order rendering;
- `DishAdminFlow`: `d:*`, `de:*`, `rn:*`, `ra:*`, `rp:*`, `dd:*`, `dx:*`;
- `ProductAdminFlow`: `p:*`, `pc:*`, `pn:*`, `pd:*`, `px:*`.

Give each flow a small public surface such as `HandleCommandAsync`,
`TryHandleCallbackAsync`, and (where needed) `TryHandleTextAsync`. The router should not
need to inspect a flow's session fields. Use phase-first text dispatch: each flow handles
text only when its own active concern claims it, and unmatched text goes to meal planning.
Remove the current `rnew:*` switch-case; no callback of that kind is generated by the UI.

Run focused tests and the full suite for each review unit. These extractions are
structural only; do not introduce generic abstractions yet.

### 3. Replace stringly typed list branching with a typed descriptor

Extract `AdminListPresenter` from `ShowPagedListAsync` and `ChangeListPageAsync`.
Replace `kind == "dishes"` / `kind == "products"` branches with a typed descriptor,
for example:

```csharp
public sealed record AdminListDefinition<T>(
    AdminListKind Kind,
    string SelectionPrompt,
    string EmptyMessage,
    string PageCallbackPrefix,
    Func<string, IReadOnlyList<T>> Find,
    Func<T, long> Id,
    Func<T, string> Label,
    string ItemCallbackPrefix);
```

Prefer an enum or sealed definition over stored free-form strings. Persist the enum value
or a stable identifier in list state. The presenter should own token generation, current
page validation, item slicing, previous/next buttons, and send-versus-edit behaviour.
Dish and product flows supply their definitions.

At the data boundary, replace `ListDishes`/`ListProducts`' implicit `Take(30)` result
with a query that returns a page plus `TotalCount`, or returns all matching summaries if
the expected data volume remains intentionally small. The UI page size must be the only
effective user-visible cap. Add tests with at least 31 matching records and verify the
last record is reachable.

### 4. Extract small shared admin mechanics, not a generic entity flow

After the flows are separate, extract only proven common helpers:

- `EntityCallbackParser.TryParseId` for safe `prefix:id` parsing;
- `MessageLifecycle` for delete-if-known and send-or-edit mechanics;
- `RenameInputValidator` for trimming and empty normalized-name validation;
- optional `DeleteConfirmationPresenter` for the confirmation screen shape.

Keep these responsibilities parameterized by explicit callbacks and message text. For
example, duplicate-name errors and post-rename detail rendering remain owned by
`DishAdminFlow` and `ProductAdminFlow` because their behaviour differs.

Do not create a base `EntityCrudFlow<T>` unless a third resource demonstrates the same
lifecycle with no additional conditionals. A base class that knows about aliases,
ingredients, categories, or propagation would be less maintainable than the current
duplication.

### 5. Split persisted interaction state by active concern

Replace the broad `Session` bag with an explicit persisted envelope, for example:

```text
ConversationState
├── PlanningState?             plan lines, matching, ingredient editing, categories
├── DishRenameState?           dish ID, token, aliases, page, prompt ID
├── ProductRenameState?        product ID and prompt ID
└── AdminListState?            kind, token, search, page, message ID
```

Use a single active modal flow. Reject unrelated modal starts with the confirmed clear
message and do not replace or mutate the active state. Separate concern states are optional
only if they remain consistent with this concurrency rule.

Avoid constructing a new state object that replaces all persisted state. Provide narrow
load/save/clear operations such as `SaveDishRenameState` and `ClearProductRenameState`.
Do not implement backwards-compatible deserialization for the old session JSON. The
limited user base and restartable active sessions make safe clearing of obsolete sessions
acceptable. Malformed or obsolete state may be cleared on first load.

Add restart and cross-flow tests before deleting the old session fields.

### 6. Decompose planning, category assignment, and checklist responsibilities

Keep `MealPlanningFlow` responsible for interpreting incoming meal plans, dish matching,
creating/editing dishes, and advancing the plan.

Extract `CategoryAssignmentFlow` as one review unit, covering unknown-product collection,
optional batch LLM assignment, category prompt ordering, and applying a selected category.
Keep plan advancement and dish matching in `MealPlanningFlow`.

Extract `ShoppingChecklistService` and `ShoppingChecklistRenderer` in a separate review
unit. The service owns load/save, stale-token validation, item toggling, and page and
visibility state transitions. The renderer owns page text, button rows, copy-message
layout, and page calculation.

The service returns a view or state transition; the renderer contains no store access; the
conversation flow remains responsible for Telegram send/edit/delete calls. This makes
checklist state rules testable without a messenger and avoids mixing plan progression with
checklist pagination. Preserve current LLM validation and observable messenger behavior in
the category-assignment extraction.

### 7. Segregate the storage interface by consumer

Introduce consumer-focused interfaces without immediately splitting the SQLite class or
database connection:

- `IDishRepository` — dish names, aliases, dishes, save/rename/delete;
- `IProductRepository` — product categories, product listing/details, rename/delete,
  dishes using a product;
- `ICategoryRepository` — category ordering;
- `ISettingsStore` — portions and settings;
- `ISessionStore` and `IChecklistStore` — serialized interaction persistence;
- `IAuthorizationStore` and `IUpdateReceiptStore` — Telegram access and idempotency;
- `IDatabaseBackup` — backup operation.

Let `SqliteGroceryStore` implement these interfaces initially, then inject each consumer
with the smallest interface it needs. This preserves the existing transaction and locking
model while making coupling visible. Split into separate SQLite repository classes only
if tests or maintenance show the implementation itself needs independent ownership.

### 8. Cleanup and verification

1. Remove obsolete `Session` fields, string list-kind branches, and duplicated helpers.
2. Keep callback prefixes stable; if any must change, version them and accept old ones as
   stale rather than misinterpreting them.
3. Run `dotnet test GroceryHelper.sln` after each completed step and once after cleanup.
4. Manually exercise `/dishes`, `/products`, dish ingredient edit, dish alias rename,
   product category/rename/delete, plan creation, and checklist paging in Telegram.
5. Review SQL query plans only if pagination is moved into SQLite; ensure normalized-name
   search still has the same case/normalization semantics.

## Suggested delivery slices

Use these as separate, independently buildable and behavior-preserving review units, in
order. Do not combine neighboring units just because they touch the same files:

1. Characterization tests only.
2. Typed paginated-list presenter and removal of the 30-item cap.
3. Thin command/callback router; leave flow implementations in place.
4. `CategoryOrderFlow` extraction.
5. `DishAdminFlow` extraction.
6. `ProductAdminFlow` extraction.
7. Explicit interaction-state model and single-active-modal enforcement.
8. `ShoppingChecklistService` and `ShoppingChecklistRenderer` extraction.
9. `CategoryAssignmentFlow` extraction.
10. Consumer-focused storage interfaces.
11. Obsolete-field/helper cleanup and final verification.

Run focused tests for each review unit and `dotnet test GroceryHelper.sln` before
considering it complete. No database migration is needed for the early slices; session
JSON compatibility is intentionally not required, as noted above. Manually exercise
`/dishes`, `/products`, dish ingredient edit, dish alias rename, product
category/rename/delete, plan creation, and checklist paging during final verification.
Review SQL query plans only if pagination moves into SQLite, while preserving
normalized-name search semantics.

## Acceptance criteria

- No class combines command routing, both resource-admin flows, and presentation logic.
- List rendering and navigation contain no string-kind conditional branches.
- A user can reach results beyond the old 30-item cap.
- Starting a conflicting flow is rejected without changing the active persisted state.
- Dish-specific behaviour (ingredients and aliases) and product-specific behaviour
  (categories and ingredient propagation) remain unchanged.
- Checklist behaviour remains unchanged and its core transitions can be unit-tested
  without a messenger.
- All tests pass, including new stale-callback, restart, cross-flow, and >30-result cases.
