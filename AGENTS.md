# Istruzioni per gli agenti

Prima di intervenire, leggere [`.agents/CONTEXT.md`](.agents/CONTEXT.md), il
[README](README.md) e le sezioni pertinenti di
[docs/studio-windows-nativo.md](docs/studio-windows-nativo.md).

## Ambito e vincoli

- Questo repository è il nuovo progetto Mantis Windows nativo. `mantis-clone`
  è un progetto distinto e una fonte di riferimento: non modificarlo né copiare
  database, credenziali o binari legacy senza richiesta esplicita.
- L'obiettivo è una UI Windows senza WebView. La scelta tra WPF, WinUI 3 e
  backend .NET o Node/Next non è ancora definitiva: trattare WPF come candidato
  per il prototipo, non come architettura approvata.
- I flussi locali e i tornei devono funzionare offline. Le funzioni di
  classifica remota richiedono rete.
- Preservare gli archivi SQLite esistenti. Prima di proporre modifiche allo
  schema o alle migrazioni, specificare backup, compatibilità e percorso di
  recupero.
- Separare i risultati misurati dalle stime. Le misure di memoria richiedono
  Windows e un confronto ripetibile con la stessa versione e lo stesso flusso.
- Non includere segreti, database utente o dati personali nei test, nelle
  fixture o nel repository.

## Verifica e cambiamenti

- Leggere le istruzioni e le guide aggiornate degli strumenti .NET scelti prima
  di creare o modificare progetti.
- Verificare su Windows i flussi desktop, l'installazione offline e la
  compatibilità SQLite quando la modifica li coinvolge.
- Non creare commit, release o repository remoti senza richiesta esplicita.

## Collaudo grafico su Windows

- Su questo PC sono disponibili VM QEMU/KVM usate per i collaudi precedenti:
  Windows 11 in `/home/gianmarco/WebDev/.mantis-native-win11.FMeDC7` e
  Windows 10 in `/home/gianmarco/WebDev/.mantis-native-win10.5YQGKr`.
  Sono risorse locali facoltative, non parte del repository: se mancano,
  usare una VM Windows equivalente e segnalare il limite.
- Per confronti grafici e verifiche WPF usare un profilo di test e una copia
  isolata della VM (overlay QCOW2, copie di firmware e TPM), senza modificare
  i dischi originali o usare archivi personali. Seguire la procedura in
  [`docs/collaudo-prototipo.md`](docs/collaudo-prototipo.md) e riportare
  risultati, condizioni e differenze osservate. La sola build Linux non
  sostituisce un collaudo desktop Windows.
