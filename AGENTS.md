# NES / Dendy recompiler

Read starting.point.txt and current.task.txt first. Keep the project independent.
Use ../recompiler-genesis-to-csharp as a read-only design reference when available.
Keep permanent context in starting.point.txt and progress in current.task.txt.
Keep only .txt guides in resources.howto/. See resources.howto/howto.take-a-task.txt.
Move finished tasks to resources.history/task.NAME.txt when complete.

## Development

- Keep the CPU interpreter in reference/ for tests only. Production code in src/ must never depend on it.
- Keep ROMs, saves, captures and game-specific data out of version control. Build small fixtures in memory.
- Write a named failing test, verify the failure, make the smallest fix, then run the full suite.
- Never weaken, delete, rename or skip a passing test without the user's approval.
- Use NUnit [Test], snake_case names like feature_should_expected_behavior and // Arrange, // Act, // Assert.
- Keep fast tests separate from long gameplay checks.

## C# style

Use descriptive names and braces. Avoid ternary operators. Prefer pattern matching and switch expressions.
Use instances except for constants, factories creating their own type and language or framework requirements.
Only the three test section markers above are allowed as code comments.
