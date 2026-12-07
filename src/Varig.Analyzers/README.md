# Varig.Analyzers

Checks [Varig](https://www.nuget.org/packages/Varig) workflow code while you build. It warns about code that breaks determinism, so you find the problem before a replay does.

```shell
dotnet add package Varig.Analyzers --prerelease
```

The analyzers run only in the compiler. The package adds no dependency to your application.

## Rules

| Rule | Severity | What it reports |
| --- | --- | --- |
| [VARIG001](https://vulthil.github.io/Varig/main/articles/analyzers.html#varig001) | Warning | Workflow code that reads the clock outside a step, such as `DateTime.UtcNow`. Read `context.Now` instead. |

A rule checks a workflow class's `RunAsync`, its constructors and initializers, and the members of the class that they call. Code that only steps reach is step code, so no rule reports it.

## Learn more

- [Analyzers](https://vulthil.github.io/Varig/main/articles/analyzers.html) and [determinism rules](https://vulthil.github.io/Varig/main/articles/determinism.html)
- [Documentation](https://vulthil.github.io/Varig/) and [source code](https://github.com/Vulthil/Varig)
