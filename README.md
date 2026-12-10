# Mantis Windows Native

Nuovo progetto per studiare e sviluppare una versione Windows nativa di Mantis
2.0, senza WebView. Il progetto parte vuoto: framework e architettura non sono
ancora stati scelti per l'implementazione.

## Requisiti di partenza

- Le funzioni locali, inclusi tornei e dati SQLite, devono funzionare offline.
- La classifica online richiede una connessione Internet.
- Gli archivi Mantis 2.0 esistenti devono essere preservati e migrati senza
  perdita di dati.
- Prima di decidere la migrazione completa, confrontare la memoria della
  versione attuale con un prototipo nativo su Windows.

Lo studio preliminare valuta WPF come candidato per un prototipo iniziale e
distingue una UI nativa con backend attuale da una riscrittura completa .NET.
Questa valutazione non costituisce ancora una decisione architetturale.

Per le istruzioni di lavoro leggere [AGENTS.md](AGENTS.md) e
[.agents/CONTEXT.md](.agents/CONTEXT.md). Lo studio completo è in
[docs/studio-windows-nativo.md](docs/studio-windows-nativo.md).

## Riferimenti

- Applicazione Mantis 2.0 esistente: https://github.com/GianmarcoRuffi/mantis-clone
- Distribuzione Windows corrente e gate di rilascio:
  [docs/agenti/windows.md](https://github.com/GianmarcoRuffi/mantis-clone/blob/main/docs/agenti/windows.md)
