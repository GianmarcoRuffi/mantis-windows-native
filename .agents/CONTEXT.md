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

## Decisioni e questioni aperte

- È stata scelta la direzione di esplorare una vera UI nativa senza WebView.
- Lo studio raccomanda di misurare prima la versione corrente su Windows e di
  valutare un prototipo WPF che mantenga inizialmente il backend Node/Next.
- WPF è una candidata per un prototipo, non una scelta definitiva approvata.
- È ancora da decidere se mantenere un backend locale Node/Next o migrare anche
  servizi, accesso SQLite e migrazioni a .NET.
- Non esiste ancora una baseline Windows verificata per RAM o tempi di avvio:
  l'analisi preliminare è stata svolta su Linux.

Prima di fare cambiamenti che impegnano il progetto a una delle architetture
aperte, descrivere le conseguenze per offline, migrazioni SQLite, PDF, timer,
classifica e memoria e chiedere conferma.
