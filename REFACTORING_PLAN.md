# Project Structure Refactoring Plan

## Goals

- Translate `README.md` into clear, idiomatic English while preserving setup,
  configuration, deployment, and operational instructions.
- Split the current executable into `GroceryHelper.Core` and
  `GroceryHelper.Telegram`, with a dependency direction that allows a future
  `GroceryHelper.RestApi` to reuse core functionality.
- Separate data-only models from behavior-bearing services. Keep each C# type
  in its own file under a dedicated `Models` or `Services` folder (or a
  domain-specific subfolder beneath one).

## Target structure

```text
src/ # Production projects
  GroceryHelper.Core/ # Reusable business logic and data contracts
    GroceryHelper.Core.csproj
    Catalog/ # Dish and product catalog types
      Dish.cs
      DishAlias.cs
      DishNameEntry.cs
      DishSummary.cs
      Ingredient.cs
      DefaultCategories.cs
      ProductCategoryAssignment.cs
      ProductInfo.cs
    Matching/ # Dish matching models and logic
      MatchCandidate.cs
      MatchKind.cs
      MatchResult.cs
      DishMatcher.cs
    Parsing/ # Text and ingredient parsers
      IngredientTextParser.cs
      ListParser.cs
      TextNormalizer.cs
    Persistence/ # Storage contracts, SQLite implementation, and migrations
      IAuthorizationStore.cs
      ICategoryRepository.cs
      IChecklistStore.cs
      IDatabaseBackup.cs
      IDishRepository.cs
      IProductRepository.cs
      ISessionStore.cs
      ISettingsStore.cs
      IUpdateReceiptStore.cs
      Migrations.cs
      Migrator.cs
      SqliteGroceryStore.cs
    Shopping/ # Shopping-list data and operations
      Models/ # Shared shopping data contracts
        Amount.cs
        ParsedLine.cs
        PlannedDish.cs
        ShoppingItem.cs
        ShoppingList.cs
        Source.cs
      Services/ # Shopping-list construction and plain item formatting
        ShoppingListAccumulator.cs
        ShoppingListBuilder.cs
        ShoppingListFormatter.cs
    Llm/ # LLM configuration and client services
      LlmOptions.cs
      Services/ # LLM service contracts, parsing, and implementations
        ILlmClient.cs
        LlmResponseParser.cs
        NullLlmClient.cs
        OpenAiCompatibleLlmClient.cs
  GroceryHelper.Telegram/ # Telegram bot executable and transport integration
    GroceryHelper.Telegram.csproj
    appsettings.json
    Program.cs
    Properties/ # Local launch profiles
      launchSettings.json
    Admin/ # Bot administration flows and presentation
      Models/ # Admin-list data contracts
        AdminListDefinition.cs
        AdminListKind.cs
      Services/ # Admin workflows and presenters
        AdminListPresenter.cs
        AdminListPresenters.cs
        CategoryAssignmentFlow.cs
        CategoryOrderFlow.cs
        DishAdminFlow.cs
        ProductAdminFlow.cs
        RenameInputValidator.cs
    Backup/ # Backup coordination and Telegram delivery
      BackupRunner.cs
      BackupService.cs
    Bot/ # Bot hosting, command routing, and conversation orchestration
      TelegramOptions.cs
      BotController.cs
      BotService.cs
      CommandHandler.cs
      CommandRouter.cs
      ConversationEngine.cs
      MessageLifecycle.cs
      PinEnrollmentHandler.cs
    Messaging/ # Telegram messaging contracts and adapters
      Models/ # Message and callback data contracts
        Button.cs
        CallbackData.cs
      Services/ # Messaging helpers and Telegram adapter
        Buttons.cs
        CallbackDataParser.cs
        IMessenger.cs
        TelegramMessenger.cs
    Session/ # Conversation session data and storage
      Session.cs
      PlannedLine.cs
      States/ # Per-session interaction state models
        AdminListState.cs
        CategorySelectionState.cs
        DishEditState.cs
        DishRenameState.cs
        InteractionKind.cs
        PlanningState.cs
        ProductRenameState.cs
      SessionStorage.cs
    Shopping/ # Telegram-facing checklist models and operations
      Models/ # Checklist presentation data
        ChecklistActionResult.cs
        ChecklistMessageView.cs
        ChecklistPageView.cs
        ShoppingChecklist.cs
        ShoppingChecklistItem.cs
      Services/ # Checklist behavior, Telegram rendering, and message formatting
        ShoppingChecklistRenderer.cs
        ShoppingChecklistService.cs
        TelegramShoppingListFormatter.cs
tests/ # Automated test projects
  GroceryHelper.Core.Tests/ # Tests for reusable core behavior
    GroceryHelper.Core.Tests.csproj
    Core/ # Parsing, matching, and shopping-list tests
      DishMatcherTests.cs
      IngredientTextParserTests.cs
      ListParserTests.cs
      ShoppingListBuilderTests.cs
      ShoppingListFormatterTests.cs
      TextNormalizerTests.cs
    Persistence/ # Persistence and migration tests
      MigratorTests.cs
      SqliteGroceryStoreTests.cs
    Llm/ # LLM client and response parsing tests
      LlmResponseParserTests.cs
      OpenAiCompatibleLlmClientTests.cs
  GroceryHelper.Telegram.Tests/ # Tests for Telegram-facing behavior
    GroceryHelper.Telegram.Tests.csproj
    Conversation/ # Command, conversation, and Telegram-message tests
      CallbackDataParserTests.cs
      CommandHandlerTests.cs
      ConversationEngineTests.cs
      PinEnrollmentHandlerTests.cs
      ShoppingChecklistServiceTests.cs
      TelegramShoppingListFormatterTests.cs
    Support/ # Telegram test doubles and captured messages
      FakeLlm.cs
      FakeMessenger.cs
      Sent.cs
      SentFile.cs
```

The tree lists every planned source and test file; the existing repository-level
files and the `docs/`, `infra/`, and `.github/` trees remain in place. The
placement is a starting point for the type-by-type classification in step 3:
if an existing type contains behavior, split that behavior into a service
instead of preserving it in a model. Keep configuration models with the
project that consumes them; only shared configuration contracts belong in
Core. Group files by subject first, then use `Models` and `Services`
subfolders where that avoids singleton or one-child wrapper folders. Place a
folder's contents directly in its parent when it is the parent's only
subfolder, and place singleton files directly in their subject folder rather
than creating a one-file subfolder. `LlmOptions` is a model; the LLM client
abstraction, parser, and implementations are services under `Llm/Services/`.
Keep the singleton options type directly under `Llm/`; the `Services/`
subfolder is intentional because it groups the remaining LLM types.
`PlannedLine` belongs with session/planning data, while callback data is a
messaging model; move its parsing behavior into `CallbackDataParser`.

`GroceryHelper.Telegram` is the executable composition root and contains
Telegram SDK integration, update/command handling, bot-specific flows,
messaging, enrollment, and Telegram delivery of backups. It references Core.

`GroceryHelper.Core` is a reusable class library and must not reference
`Telegram.Bot` or Telegram-specific types. It owns shared business rules,
anemic data contracts, and the services and abstractions needed to perform
shared operations. Keep infrastructure that is not Telegram-specific (such as
SQLite persistence and LLM clients) reusable from Core where practical; expose
it through interfaces so transports do not depend on implementation details.
Do not add `GroceryHelper.RestApi` in this refactor.

## Plan

### 1. Translate the README

- Translate every Russian section, heading, table entry, comment, and example
  into English; retain command names, environment variable names, secret names,
  paths, and product/provider identifiers exactly.
- Review the deployment and security instructions for accuracy after
  translation, especially the Azure, LLM, and backup sections.

### 2. Establish the project boundary

- Add `src/GroceryHelper.Core/GroceryHelper.Core.csproj` as a class library.
- Rename/recreate the current executable project as
  `src/GroceryHelper.Telegram/GroceryHelper.Telegram.csproj`; move the
  composition root and Telegram hosting code there.
- Move reusable domain logic and non-Telegram data/LLM contracts and
  implementations into Core. Move Telegram transports, Telegram-facing
  orchestration, and bot configuration into Telegram.
- Add a project reference from Telegram to Core; keep the reverse dependency
  absent. Add only the package references each project needs.
- Update the solution, test project references, Docker build/publish paths,
  CI/release workflows, launch settings, and README run commands to use the
  new project paths and assembly name.

### 3. Separate models and services

- Classify every type by responsibility:
  - **Models** contain only data shape (including DTOs, options/configuration
    contracts, enums, and persistence records); no behavior or dependencies on
    service implementations.
  - **Services** contain behavior, orchestration, parsing, formatting,
    validation, matching, persistence, and external-client operations. Service
    interfaces belong with services.
- Organize files by subject first. Within a subject, use `Models` and
  `Services` subfolders when both groups are needed and the folders will not
  be redundant wrappers. Keep singleton files directly in the subject folder
  rather than creating one-file folders; collapse a folder that would be the
  subject's only subfolder, except for intentional groupings such as
  `Core/Llm/Services`.
- Keep one type per source file and name the file after the type. This
  includes splitting `CallbackData.TryParse` into the `CallbackDataParser`
  service while keeping `CallbackData` as a messaging model.
- Keep Telegram HTML escaping and message-size chunking in
  `TelegramShoppingListFormatter`; Core's `ShoppingListFormatter` only formats
  reusable, plain shopping-list items.
- Preserve the tree's specific placements: `LlmOptions` is a model directly
  under `Core/Llm`, other LLM types are services under `Core/Llm/Services`,
  `PlannedLine` is session/planning data, and session state types go under
  `Session/States`.
- Split files that currently declare multiple types, then update namespaces
  and call sites. Do not move a type into Core if its contract depends on
  Telegram SDK types.
- Keep the existing `CONTRIBUTING.md` rules aligned with the resulting
  folder/type conventions.

### 4. Migrate tests and verify behavior

- Move domain/service tests into `GroceryHelper.Core.Tests` and Telegram
  orchestration/integration tests into `GroceryHelper.Telegram.Tests`.
- Keep shared test doubles in the narrowest suitable test support project;
  avoid making production projects depend on test helpers.
- Confirm Core builds without Telegram packages and Telegram builds against
  Core.
- Run the full solution test suite and Docker build; verify local run commands,
  configuration binding, SQLite data location, Telegram polling, and release
  publish paths remain valid.

## Completion criteria

- README content is English and retains all existing operational guidance.
- The solution contains the Core library and Telegram executable with only
  Telegram depending on Core.
- Models are anemic, all C# types have dedicated, correctly named files, and
  subject folders use `Models`/`Services` subfolders where appropriate.
- Tests, CI, Docker, and deployment workflows use the new project layout and
  pass their relevant checks.
- Core can be referenced by a future REST API without bringing in Telegram
  dependencies.
