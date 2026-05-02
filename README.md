# MultiAgentWinForms V11

Wersja 11 rozszerza aplikację o trzy tryby pracy agentów:
- Ollama lokalnie
- OpenAI przez API key
- Mixed

## Najważniejsze zmiany
- nowy wybór `Agent provider (Ollama / OpenAI / Mixed)` w formularzu
- osobne pola konfiguracyjne dla Ollama i OpenAI
- w trybie pojedynczym wszystkie agenty używają wybranego providera
- w trybie `Mixed` routing jest domyślnie ustawiony tak:
  - Planner -> OpenAI
  - Executor -> Ollama
  - Tester -> Ollama
  - Verifier -> OpenAI
- screenshot analyzer pozostał niezależny i nadal może działać przez OllamaVision albo OpenAI-compatible endpoint

## Domyślne ustawienia
- Ollama:
  - Base URL: `http://localhost:11434`
  - Model: `qwen3:14b`
- OpenAI:
  - Base URL: `https://api.openai.com/v1`
  - Model: `gpt-5.4-mini`

## Uwagi
- Dla OpenAI wymagany jest poprawny API key.
- W trybie `Mixed` wymagane jest jednoczesne poprawne skonfigurowanie Ollama i OpenAI.
- Endpoint `/v1/responses` oraz autoryzacja Bearer są zgodne z oficjalną dokumentacją OpenAI. 


## V11 v2 adaptive mixed routing
- Planner: OpenAI in Mixed mode
- Executor: OpenAI for coding/refactor tasks; otherwise Ollama with OpenAI fallback on failure
- Tester: OpenAI for console/stdout/CLI tasks; otherwise Ollama with OpenAI fallback on failure
- Verifier: OpenAI in Mixed mode
- Reduced default attempts to 5 to avoid repetitive no-progress loops
- Hardened JSON extraction/normalization in AgentAiClient


V12.1 additions:
- Injection/session tool service for reusable aliases like {{referenceFolder}}, {{searchFolder}}, {{primaryExePath}}, {{workspaceRoot}}.
- Agents can store and resolve long paths without repeating them in every tool call.

V14 adds a dedicated WebAgent that specializes in authenticated browser sessions, semantic page exploration, and web workflow transitions before ExecutorAgent takes over.


## V15 desktop-state driver layer

V15 extends the interactive desktop tooling with a desktop-state snapshot and structured focus/interaction helpers. The agent can now reason about:
- active window
- focused element
- mouse coordinates
- candidate interactive controls
- preferred interaction mode for a control

The intended operating order for GUI tasks is now:
1. snapshot current desktop state
2. inspect focus or interaction plan when the action is ambiguous
3. perform a structured control action
4. wait for the expected state transition
5. rescan only when needed


## V15.1 FlaUI migration
- Desktop state automation now uses `FlaUI.UIA3` instead of `System.Windows.Automation`.
- Structured GUI actions prefer FlaUI patterns before Win32 mouse/keyboard fallbacks.
