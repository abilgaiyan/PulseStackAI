# Tutorial code

The code for the video tutorial series, one folder per episode. Each episode is a complete console project.

| Episode | Folder | Needs |
|---|---|---|
| 1. Hello, AI in .NET | `Episode01` | nothing (offline) |
| 2. A real model, and switching provider | `Episode02` | a free Groq key in `GROQ_API_KEY` |
| 3. Tools: let the agent look things up | `Episode03` | nothing offline; or `GROQ_API_KEY` for a real model |
| 4. Workflows: steps and branches | `Episode04` | nothing offline (rule-based stand-in model); or `GROQ_API_KEY` |
| 5. Knowledge: answer from your documents | `Episode05` | nothing offline (word-matching stand-in); or `OPENAI_API_KEY` for real embeddings and answers |
| 6. Save the index (file or PostgreSQL) | `Episode06` | nothing offline; `OPENAI_API_KEY` for real embeddings; `PULSESTACK_POSTGRES` (a connection string) to save in PostgreSQL |

Windows PowerShell:

```powershell
dotnet run --project samples/Tutorial/Episode01

$env:GROQ_API_KEY = "your-key"
dotnet run --project samples/Tutorial/Episode02
```

macOS and Linux:

```bash
dotnet run --project samples/Tutorial/Episode01

GROQ_API_KEY=your-key dotnet run --project samples/Tutorial/Episode02
```

Episode 1 prints a fixed sentence on purpose: the model is a scripted one, so it works without a key and is repeatable in tests. Episode 2 needs network access and has not been run against a live Groq key yet.
