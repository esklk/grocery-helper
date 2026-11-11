# Sample inputs

Raw text exactly as supplied by the owner (meal headers, numbering, `х N` multipliers, typos such as «Лолось» and
«Шнитке», quantity notes). Test data only. Normalize per Step 2 of `../01-quality-check-runbook.md`.

| File | Content |
| --- | --- |
| `dishes-plan-a.txt` | Weekly dish plan A (Завтрак / Обед / Ужин, numbered, `х N`) |
| `dishes-plan-b.txt` | Weekly dish plan B (unnumbered, `х N` / `Х N`) |
| `products-list-a.txt` | Shopping list A |
| `products-list-b.txt` | Shopping list B (includes quantity notes in parentheses and non-food items) |

## Notes for the agent and the human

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
