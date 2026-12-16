# AI assistant

The assistant is in the right-hand panel. Type the request and press Enter (Shift+Enter for a new line), or dictate it with the 🎤 button, which opens Windows voice typing (Win+H).

## What to ask
- **compose**: *“compose a melancholic waltz for piano and cello”*, *“a cheerful march for band in B flat”*
- **arrange**: *“add drums”*, *“add a bass line”*, *“harmonize the melody”*
- **change**: *“make it faster”*, *“move it to D minor”*, *“change the melody of bar 5”*
- **continue** a recording: *“continue my melody”*
- **lyrics**: *“write English lyrics for the melody”*
- **questions**: *“which chords are in the second part?”*

Every answer that changes the tune is a **new version**: Ctrl+Z goes back, Ctrl+Y forward. If the AI miscounts a bar, CorbolMusic makes it fix it automatically.

## Working on a section
Select a note, a bar or several bars of one or more voices on the score (click, drag, Shift+click): the request applies **only there**. The assistant sends back only the changed bars and CorbolMusic checks that the rest of the tune is identical. Right-click on the score has ready-made requests too.

## Services
Choose from **⋯ → Assistant settings**:

| Service | What you need |
|---|---|
| **Claude Code** (default) | [Claude Code](https://claude.com/claude-code) installed and a Claude subscription: **no key** |
| **Claude** (Anthropic API) | an API key |
| **OpenAI-compatible** | OpenAI, OpenRouter, Ollama, LM Studio...: address, model and key if needed |

Keys are encrypted with Windows DPAPI: only your user on this PC can read them.

With Claude Code, if you have several subscriptions with different logins, the **Account** row picks the login: *Add...* creates an account and opens Claude Code to log in, *Sign in again...* redoes it. The email of the account in use is shown next to the service.

## What is sent
The chosen service receives: the ABC text of the tab's tune, your request, that tab's conversation and, in [[Lessons]], the run statistics for the AI teacher. Nothing else from the PC.

## Memory (all Corbol apps)
*Since 0.9.1.* In the assistant settings the box **Remember the answers and reuse them without asking the AI again** turns the memory on or off. There is one switch for all the apps and services, and it is on at first.

For now only **CorbolPrompt**'s Lisp tab uses it, with `(know "question")`: CorbolMusic neither saves nor reuses answers. The answers stay on this PC, in readable files (`%LOCALAPPDATA%\Corbol\brain`); recognized passwords and keys are not saved. Turning it off deletes nothing. See [the memory](https://github.com/corbolma/CorbolPrompt/wiki/Lisp-guide#the-memory) in CorbolPrompt's wiki.
