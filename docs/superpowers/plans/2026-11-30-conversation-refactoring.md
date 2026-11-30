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

### 1. Lock down current behaviour and add characterization tests

Before moving code, add tests for the cases that cross the proposed boundaries:

1. A dish and product list render their own labels, callback prefix, page navigation, and
   empty result response.
2. Stale list-page callbacks are rejected after a new list is opened.
3. Dish/product detail, delete confirmation, rename validation, and missing-entity paths
   remain distinct.
4. Starting an admin operation while planning or editing does not silently erase the
   active plan/edit state. Decide and document the product behaviour: either reject the
   conflicting operation or retain independent UI state.
5. Checklist toggling, visibility, paging, and restart persistence remain unchanged.

Use the existing `FakeMessenger` and in-memory SQLite tests. These tests should assert
observable messages, callback data, store mutations, and stored-state survival—not private
method calls.

### 2. Separate callback and command routing from administration flows

Introduce a thin `CommandRouter` (or reduce `CommandHandler` to this role) responsible
only for:

1. parsing `/command` and its argument;
2. removing an optional `@bot` suffix;
3. dispatching command names and callback prefixes to injected flow handlers;
4. retaining top-level commands such as `/help`, `/cancel`, `/backup`, and `/portions`
   until their own small handlers are extracted.

Move the following code as cohesive units without changing callback data:

- `CategoryOrderFlow`: `/categories`, `cu:*`, and category-order rendering;
- `DishAdminFlow`: `d:*`, `de:*`, `rn:*`, `ra:*`, `rp:*`, `dd:*`, `dx:*`;
- `ProductAdminFlow`: `p:*`, `pc:*`, `pn:*`, `pd:*`, `px:*`.

Give each flow a small public surface such as `HandleCommandAsync`,
`TryHandleCallbackAsync`, and (where needed) `TryHandleTextAsync`. The router should not
need to inspect a flow's session fields.

Run the full suite after each extraction. This step is structural only; do not introduce
generic abstractions yet.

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

Alternatively, use separate storage records/keys per concern if independent flows are
allowed concurrently. Choose one concurrency rule and enforce it consistently:

- **single active modal flow:** reject unrelated modal starts with a clear message; or
- **independent states:** preserve planning while list browsing and isolate destructive
  admin state from planning state.

Avoid constructing a new state object that replaces all persisted state. Provide narrow
load/save/clear operations such as `SaveDishRenameState` and `ClearProductRenameState`.
Maintain backwards-compatible JSON deserialization for existing sessions or safely clear
only malformed/obsolete state on first load.

Add restart and cross-flow tests before deleting the old session fields.

### 6. Decompose the planning and checklist responsibilities

Keep `MealPlanningFlow` responsible for interpreting incoming meal plans, dish matching,
creating/editing dishes, and advancing the plan.

Extract these collaborators from `ConversationEngine`:

- `CategoryAssignmentFlow`: unknown-product collection, optional batch LLM assignment,
  category prompt ordering, and applying a selected category;
- `ShoppingChecklistService`: load/save, stale-token validation, item toggling, page and
  visibility state transitions;
- `ShoppingChecklistRenderer`: page text, button rows, copy-message layout, and page
  calculation.

The service returns a view or state transition; the renderer contains no store access; the
conversation flow remains responsible for Telegram send/edit/delete calls. This makes
checklist state rules testable without a messenger and avoids mixing plan progression with
checklist pagination.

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

1. Characterization tests and typed paginated-list extraction.
2. Router plus separate dish/product/category flows.
3. Explicit interaction-state envelope and cross-flow safety tests.
4. Checklist service/renderer extraction.
5. Storage-interface segregation and cleanup.

Each slice should be independently reviewable and deployable. No database migration is
required for the first two slices; session JSON evolution should be handled defensively
when slice 3 is introduced.

## Acceptance criteria

- No class combines command routing, both resource-admin flows, and presentation logic.
- List rendering and navigation contain no string-kind conditional branches.
- A user can reach results beyond the old 30-item cap.
- Starting one flow cannot silently erase unrelated persisted state.
- Dish-specific behaviour (ingredients and aliases) and product-specific behaviour
  (categories and ingredient propagation) remain unchanged.
- Checklist behaviour remains unchanged and its core transitions can be unit-tested
  without a messenger.
- All tests pass, including new stale-callback, restart, cross-flow, and >30-result cases.
