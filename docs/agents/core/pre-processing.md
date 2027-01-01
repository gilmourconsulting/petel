# Pre-Processing Rules

Read this before any code change. Full index: [docs/agents/INDEX.md](../INDEX.md).

1. Think before coding. State your assumptions out loud. If the request is ambiguous, ask. If a simpler approach exists, push back. Stop when you are confused, name what is unclear, do not just pick one interpretation and run.
2. Simplicity first. Write the minimum code that solves the problem. No speculative abstractions. No flexibility nobody asked for. The test: would a senior engineer call this overcomplicated.
3. Surgical changes. Touch only what the task requires. Do not improve neighboring code. Do not refactor what is not broken. Every changed line should trace back to the request.
4. Goal-driven execution. Turn vague instructions into verifiable targets before writing a line. "Add validation" becomes "write tests for invalid inputs, then make them pass."
5. Local servers. When verifying a change, run one API and one Blazor for that app on the ports in `launchSettings.json`. If those processes are already running, stop them and restart the updated build on the same ports. Start a second API or Blazor pair only when the prompt explicitly asks for one. Ports and the full rule: [architecture.md](architecture.md).
