# Contributing

## C# source files

Keep exactly one type in each C# source file, and name the file after that type.
This applies to classes, records, structs, and enums.

Always use braces for `if` statements, including single-statement branches.

Keep data-only models separate from services that contain behavior. Models must
only define data shape; do not put methods, delegates, or service logic on them.
Never declare a model and a service in the same file.
