# Mantis Windows Native

Applicazione desktop WPF e .NET 10 per gestire tornei Mantis offline e
consultare la classifica generale online. L’archivio SQLite mantiene il
formato Mantis 2.0.6. Il pacchetto Windows x64 include il runtime .NET.

## Compilazione e installazione

```sh
dotnet test
dotnet publish src/Mantis.Desktop -c Release -r win-x64 --self-contained -o artifacts/win-x64
```

Per una prova senza installer, avviare `Mantis.Desktop.exe` dalla cartella
pubblicata, lasciando accanto all’eseguibile tutti i file del publish.

Su Windows x64, generare l’installer con [.NET 10](https://learn.microsoft.com/en-us/dotnet/core/install/windows)
e [Inno Setup 6](https://jrsoftware.org/inno-setup/downloads):

```powershell
.\windows\package.ps1 -Version 0.1.0
```

Lo script scrive l’installer e `SHA256SUMS.txt` in
`artifacts/installer`. Il percorso di installazione è personalizzabile.
I dati operativi restano nel profilo Windows dell’utente.

## Tornei e classifica

Creare un archivio oppure importare una copia della 2.0.6. Da **Giocatori**
si apre l’anagrafica. Lasciando vuoto l’UDE viene assegnato un codice locale
progressivo `ATMP00001`, come nel Mantis originale; i codici già assegnati
restano invariati. La numerazione riparte dal massimo ATMP ancora presente
nell’archivio, inclusi i codici storici importati. Dopo aver creato un torneo, **Gestisci torneo** apre
iscrizioni, metadati, generazione dei turni, annullamento, recupero, playoff
e pubblicazione dei risultati. La finestra principale mostra incontri e
classifica del turno selezionato. L’ultimo risultato conferma il turno.

**Catalogo** importa il JSON v1 dopo l’anteprima e consente di esportarlo.
Gli archivi SQLite si trasferiscono da **Esporta backup** e **Importa copia**.
I PDF di incontri e classifica sono disponibili nella finestra principale.
Le stampe degli iscritti e delle fasi playoff si trovano in **Gestisci torneo**.
Il **Timer** continua a contare quando si cambia finestra.

**Classifica generale** offre ricerca, pagine ed export PDF. Per pubblicare
un torneo Yu-Gi-Oh! chiuso, il token è richiesto al primo invio e protetto
con DPAPI nel profilo Windows. I dati del torneo e l’invio in attesa sono
nell’archivio. Dopo un errore di rete, lo stesso invio resta disponibile
per un nuovo tentativo.

La classifica online assegna un proprio ID pubblico ai giocatori con codice
ATMP: il codice locale resta nell’archivio. Se si riapre l’archivio in Mantis
2.0.6, i nuovi giocatori creati lì continuano a ricevere il codice temporaneo
previsto da quella versione.

## Importazione e rientro

1. Chiudere Mantis 2.0.6 e mantenere il suo archivio originale. Nella nativa
   scegliere **Importa copia** e indicare `mantis.db` o un backup SQLite. La
   nativa apre una copia verificata in `%LOCALAPPDATA%\Mantis Windows Native\Archivi`.
2. Al riavvio si riapre l’archivio selezionato. **Apri copia nativa** permette
   di scegliere un altro archivio del profilo.
3. Per rientrare nella 2.0.6, scegliere **Esporta backup** e chiudere entrambe
   le app. Accantonare la cartella `data` in `%LOCALAPPDATA%\Mantis 2.0`.
   Creare una nuova cartella `data` e collocarvi l’export con nome `mantis.db`.
   Aprire la 2.0.6 e verificare torneo, risultato e classifica.
4. Se le due copie hanno ricevuto modifiche, conservare entrambe e scegliere
   esplicitamente quale usare come archivio operativo prima di riprendere.

L’importazione usa il backup SQLite e applica eventuali migrazioni mancanti
solo al file temporaneo. Lo schema di riferimento proviene dal tag
`v2.0.6` di Mantis Clone, commit
`fa06701f11cd316196543e00540b19acb72beaf4`. Gli SQL e i checksum sono
in [Migrations](src/Mantis.Core/Migrations/). Una copia con migrazioni
incomplete, schema non riconosciuto o integrità compromessa viene respinta.

La [procedura di collaudo](docs/collaudo-prototipo.md) descrive le fixture e
l’interscambio. Il [rapporto Windows 11](docs/benchmark-windows11.md) riporta i
tempi di avvio e la memoria misurati sul prototipo Swiss. Il
[piano](docs/PLAN.md) definisce l’ambito del rilascio.
