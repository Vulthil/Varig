---
paths:
  - "**/*.cs"
---

# C# style

## Namespaces
- Use file-scoped namespaces that match the directory structure.

## Immutability
- Prefer immutable types unless mutability is requested.
- Prefer records for immutable types.
- Give a public record `init` properties, with `required` on the members it has when it ships: a positional record cannot get a new property without a binary break of its constructor and `Deconstruct`.

## Files Organization
- Define one type per file.

## Discriminated Unions Design
- Prefer using records for discriminated unions.
- Derive specific types from a base abstract record.
- Define the entire discriminated union in one file.
- Define one static factory class per discriminated union.
- Expose one static factory method per variant.
