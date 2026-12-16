# Assistente IA

L'assistente è nel pannello a destra. Scrivi la richiesta e premi Invio (Maiusc+Invio va a capo), oppure dettala con il pulsante 🎤, che apre la dettatura vocale di Windows (Win+H).

## Cosa chiedere
- **comporre**: *«componi un valzer malinconico per pianoforte e violoncello»*, *«una marcia allegra per banda in Si bemolle»*
- **arrangiare**: *«aggiungi una batteria»*, *«aggiungi un basso»*, *«armonizza la melodia»*
- **cambiare**: *«rendila più veloce»*, *«portala in Re minore»*, *«cambia la melodia della battuta 5»*
- **continuare** una registrazione: *«continua la mia melodia»*
- **testo**: *«scrivi un testo in italiano per la melodia»*
- **domande**: *«che accordi ci sono nella seconda parte?»*

Ogni risposta che cambia il brano è una **nuova versione**: Ctrl+Z torna indietro, Ctrl+Y avanti. Se l'IA sbaglia il conto di una battuta, CorbolMusic glielo fa correggere automaticamente.

## Lavorare su una sezione
Seleziona sullo spartito una nota, una battuta o più battute di una o più voci (clic, trascina, Maiusc+clic): la richiesta vale **solo lì**. L'assistente rimanda soltanto le battute cambiate e CorbolMusic verifica che tutto il resto del brano sia identico. Il tasto destro sullo spartito ha anche richieste pronte.

## Servizi
Si sceglie da **⋯ → Impostazioni dell'assistente**:

| Servizio | Cosa serve |
|---|---|
| **Claude Code** (predefinito) | [Claude Code](https://claude.com/claude-code) installato e un abbonamento Claude: **nessuna chiave** |
| **Claude** (API Anthropic) | una chiave API |
| **Compatibile OpenAI** | OpenAI, OpenRouter, Ollama, LM Studio...: indirizzo, modello ed eventuale chiave |

Le chiavi sono cifrate con DPAPI di Windows: le può leggere solo il tuo utente su questo PC.

Con Claude Code, se hai più abbonamenti con utenze diverse, la riga **Account** sceglie il login: *Aggiungi...* crea un account e apre Claude Code per il login, *Accedi di nuovo...* lo rifà. L'email dell'account in uso si vede accanto al servizio.

## Cosa viene mandato
Al servizio scelto vanno: il testo ABC del brano della scheda, la tua richiesta, la conversazione di quella scheda e, nelle [[Lezioni]], le statistiche dei giri per il maestro AI. Nient'altro dal PC.

## Memoria (tutte le app Corbol)
*Dalla 0.9.1.* Nelle impostazioni dell'assistente la casella **Ricorda le risposte e riusale senza richiederle all'IA** accende o spegne la memoria. È una sola per tutte le app e tutti i servizi, ed è accesa all'inizio.

Per ora la usa soltanto la scheda Lisp di **CorbolPrompt**, con `(know "domanda")`: CorbolMusic non salva e non riusa risposte. Le risposte restano su questo PC, in file leggibili (`%LOCALAPPDATA%\Corbol\brain`); password e chiavi riconosciute non si salvano. Spegnerla non cancella niente. Vedi [la memoria](https://github.com/corbolma/CorbolPrompt/wiki/Lisp#la-memoria) nella wiki di CorbolPrompt.
