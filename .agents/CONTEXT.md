# Contesto del progetto

## Obiettivo e requisiti confermati

Mantis Windows Native è il progetto separato per valutare e sviluppare una
versione nativa Windows di Mantis 2.0, senza WebView.

- Tornei, archivio locale e operazioni locali devono continuare a funzionare
  senza Internet.
- La consultazione o pubblicazione della classifica remota necessita di rete.
- I database SQLite esistenti devono restare leggibili e aggiornabili senza
  perdita di dati.
- Ridurre l'uso di memoria è desiderabile, ma non è stato fissato un obiettivo
  numerico. La dimensione dell'installer non è una priorità.

## Stato e architettura attuale

L'app di riferimento è
[mantis-clone](https://github.com/GianmarcoRuffi/mantis-clone). Su Windows
attualmente usa una finestra WinForms con WebView2; il launcher esegue Node e
Next.js in locale, con Prisma e SQLite per i dati. Include anche migrazioni del
database, generazione PDF, timer e una funzione di classifica remota.

La logica di torneo comprende regole Swiss, abbinamenti, classifiche,
eliminazione, playoff, snapshot e recupero dei turni. La parità funzionale e la
compatibilità del database sono requisiti centrali di qualsiasi migrazione.
I riferimenti tecnici e le evidenze sono raccolti in
[docs/studio-windows-nativo.md](../docs/studio-windows-nativo.md).

## Implementazione e verifiche

- Il [piano](../docs/PLAN.md) usa WPF e .NET 10. Lo studio preliminare
  documenta anche l’ipotesi con backend Node/Next.
- La soluzione separa dominio e persistenza da WPF. I flussi locali
  usano SQLite nello stesso processo. Il client rating usa HttpClient
  e la credenziale resta protetta con DPAPI nel profilo Windows.
- Le migrazioni 2.0.6 sono incorporate con i relativi checksum. Import
  ed export operano su copie verificate.
- Il [benchmark Windows 11](../docs/benchmark-windows11.md) riguarda il
  prototipo Swiss e conserva i dati grezzi. Per il pacchetto esteso
  seguire il collaudo di installazione su entrambi i sistemi del piano.
