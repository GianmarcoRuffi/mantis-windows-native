# Collaudo del prototipo

## Fixture e interscambio SQLite

Usare un checkout pulito di Mantis Clone al tag `v2.0.6` con le dipendenze
Node installate e il client Prisma generato per SQLite. Da questo repository
creare un archivio sintetico in una cartella temporanea. La cartella deve
esistere e i percorsi dei database devono essere nuovi.

```sh
node tools/reference-fixture.mjs create ../mantis-clone /tmp/mantis-qa/reference.db
MANTIS_REFERENCE_DATABASE=/tmp/mantis-qa/reference.db \
MANTIS_EXPORTED_DATABASE=/tmp/mantis-qa/export.db \
dotnet test --filter LastResultPersistsStandingAndLegacyCheckpoint
node tools/reference-fixture.mjs verify ../mantis-clone /tmp/mantis-qa/export.db
```

Il riferimento produce un torneo di quattro giocatori con un risultato
mancante al tavolo 2. Il test .NET importa l’archivio, registra la vittoria
di Test Delta e verifica la persistenza dopo riapertura. Il comando
`verify` legge il risultato con Prisma, confronta i valori con
`calculateStandings` della 2.0.6 e prova il ripristino del checkpoint
in una transazione annullata. Usare una copia di collaudo per `verify`.

## Desktop Windows offline

In una VM Windows x64 scollegata, copiare il publish e la fixture in una
cartella di prova. Usare un profilo Windows di collaudo senza archivi nativi.

Per l’accettazione manuale, ripetere il flusso con **Tab**, le frecce e
**Invio**. Prima della registrazione la classifica del primo turno è vuota.
Al tavolo 2 scegliere **2 vince**, confermare e verificare che compaia
Test Delta con un punto. Chiudere e riaprire l’app, selezionare il torneo,
verificare risultato e classifica, esportare un backup e riaprire una copia
dell’export nella 2.0.6. I dati della prova devono restare nel profilo di
collaudo.

## Benchmark Windows 11 x64

Usare l’installer pubblico della [2.0.6](https://github.com/GianmarcoRuffi/mantis-downloads/releases/tag/v2.0.6).
La dimensione di riferimento è 421.748.606 byte e lo SHA-256 pubblicato è
`21fcd23f2ea22d55a0a03bc6eb2553abf4b76cdfb0ff904c4019d2f27eeb2696`.

1. Annotare build di Windows, vCPU, RAM, tipo di disco, versione dell’app e
   hash della fixture. Installare la 2.0.6 e preparare il prototipo e
   l’archivio di prova della nativa prima di misurare.
2. Avviare almeno cinque volte ciascuna app a partire dallo stesso snapshot
   della VM e dalla stessa fixture iniziale. Ripetere nell’ordine avvio,
   riposo, apertura del torneo, ultimo risultato, classifica e riapertura.
   Nella 2.0.6 la vista Classifica legge il turno appena completato.
3. Misurare da avvio del processo a disponibilità dei comandi del torneo
   con lo stesso metodo in entrambe le app. Registrare modalità e incertezza
   del rilevamento insieme ai tempi.
4. Campionare con Performance Monitor a intervalli uguali per ogni fase.
   Registrare `ID Process`, `Working Set - Private` e `Private Bytes`.
   Attribuire i processi al PID di avvio e al suo albero e includere
   launcher, Node e WebView2 nella 2.0.6. Riportare picchi campionati per PID
   e per somma per istante. Conservare campioni e totali e riassumere
   mediana, minimo e massimo per ogni versione e fase.
5. Confrontare il guadagno osservato con la variabilità tra le prove.
   Il gate richiede anche navigazione da tastiera, round trip nella 2.0.6
   e funzionamento con rete disabilitata.

Riferimento per i [contatori di processo](https://learn.microsoft.com/en-us/windows/win32/memory/memory-performance-information).

I risultati e i CSV della prova eseguita sono nel
[confronto Windows 11](benchmark-windows11.md).

## Recupero del turno tra le versioni

Su una copia nuova della fixture, eseguire:

```sh
node tools/reference-fixture.mjs legacy-undo ../mantis-clone /tmp/mantis-qa/reference.db
MANTIS_LEGACY_RECOVERY=/tmp/mantis-qa/reference.db \
MANTIS_RECOVERY_EXPORT=/tmp/mantis-qa/native-recovery.db \
dotnet test --filter SwissResultCorrectionUndoRoundAndRecoveryKeepMatchesAndDerivedState
node tools/reference-fixture.mjs verify-recovery ../mantis-clone /tmp/mantis-qa/native-recovery.db
```

## Collaudo installer 0.1.0

Usare lo stesso `Mantis-Windows-Native-Setup-x64.exe` e la stessa fixture
nelle due VM scollegate. Il controllo esegue installazione, apertura e
chiusura del desktop, reinstallazione, disinstallazione e confronto
del checksum dell’archivio. Verifica anche l’assenza di processi figli
Node e WebView2.

```powershell
.\windows\test-install.ps1 -Setup 'D:\Mantis-Windows-Native-Setup-x64.exe' `
    -Fixture 'D:\reference.db'
# Windows 11 con percorso personalizzato
.\windows\test-install.ps1 -Setup 'D:\Mantis-Windows-Native-Setup-x64.exe' `
    -Fixture 'D:\reference.db' -InstallDir 'C:\Mantis QA\Install with spaces'
```

Per ogni collaudo usare un profilo di prova nuovo. La reinstallazione
dello stesso pacchetto esercita il percorso di sostituzione dei file
mantenendo i dati. Un aggiornamento da una versione precedente richiede
che esista il relativo installer.

Candidato locale `0.1.0`, 59.006.694 byte, SHA-256
`bba358185f6bf24785139b049bdd29b4cc73e63316c3f7fbadb2d78ac24c5962`.

| VM pulita x64 | Percorso | Collaudo offline |
| --- | --- | --- |
| Windows 10 Enterprise LTSC Evaluation, build 19044 | Predefinito | PASS |
| Windows 11 Enterprise LTSC Evaluation, build 26100 | Personalizzato con spazi | PASS |

Entrambe le VM hanno installato e reinstallato lo stesso file, aperto e
chiuso l’app e completato la disinstallazione. L’archivio ha mantenuto
lo stesso SHA-256 e il processo nativo ha passato il controllo sui figli.
Su Windows 10 è stato anche registrato l’ultimo risultato del turno
Swiss con il candidato installato. La classifica aggiornata è rimasta
disponibile dopo la chiusura e la riapertura dell’app.

Nel collaudo funzionale Windows 11, la finestra del timer è stata chiusa
e riaperta durante un conto da un minuto. Il conto riprendeva da 00:50
e alla scadenza mostrava 00:00. L’uscita audio della VM ha registrato il
segnale di scadenza.

La suite .NET in Release ha passato 70 test. Le prove di interscambio
usano fixture sintetiche e il codice Prisma della 2.0.6 per verificare
il ripristino dei checkpoint e il recupero dei turni in entrambe le
direzioni. I test di rating simulano rete assente, token rifiutato,
retry dello stesso invio e conflitto di revisione.

Sulla VM Windows 11, la 2.0.6 installata ha aperto il backup generato
dal candidato e mostrato il torneo con il risultato e la classifica
aggiornati. Il codice di riferimento ha verificato anche il ripristino
del checkpoint di quel backup.

## Identità grafica e invio alla classifica

Il riferimento visivo è Mantis 2.0.6. Su Windows confrontare alla stessa
risoluzione e scala le due app con un archivio sintetico: finestra principale,
anagrafica, torneo, classifica, timer e dialoghi. Verificare anche la finestra
alla dimensione minima, il ridimensionamento, la tastiera, l'icona delle
finestre e dei collegamenti dopo l'installazione. Registrare eventuali
scostamenti: la compilazione su Linux non verifica la resa WPF.

### Worker isolato

Serve Node 22.13+ e il repository di riferimento `../mantis-clone` con le
sue dipendenze installate. Il bridge locale esegue il codice del Worker 2.0.6
con SQLite in memoria; ascolta solo su `127.0.0.1:8787`, usa il token
sintetico `test` e perde i dati alla chiusura. Non è un emulatore del runtime
Cloudflare né usa la classifica pubblica.

```powershell
node --experimental-strip-types tools/rating-fixture-server.mjs
```

In un altro terminale, eseguire il test di integrazione del client:

```powershell
$env:MANTIS_TEST_WORKER = '1'
dotnet test -c Release --filter FullyQualifiedName~PublishesToIsolatedWorkerWhenRequested
Remove-Item Env:MANTIS_TEST_WORKER
```

Per verificare anche l'interfaccia, compilare separatamente la variante di
collaudo e avviarla sullo stesso PC del bridge:

```powershell
dotnet publish src/Mantis.Desktop -c Debug -r win-x64 --self-contained -p:MantisRatingTest=true -o artifacts/rating-test
.\artifacts\rating-test\Mantis.Desktop.exe
```

La variante mostra un avviso, punta solo al bridge e usa `%LOCALAPPDATA%\Mantis
Windows Native - Collaudo`, separato dall'archivio e dal token di produzione.
Creare un archivio e un torneo sintetici, chiudere il torneo Yu-Gi-Oh!,
pubblicare con un token errato e poi con `test`. Verificare il messaggio,
la ricevuta, la ricerca dei giocatori, il retry e il comportamento offline.
Non distribuire questa variante come installer di produzione. Le build ordinarie
usano sempre il servizio pubblico e il normale profilo.

### Invio reale

Solo dopo il collaudo isolato, usare una build ordinaria, un torneo reale
chiuso e un token autorizzato dell'organizzatore. Controllare messaggio di
successo, ricevuta e risultati nella classifica pubblica. Non registrare il
token nel rapporto di collaudo. Se mancano torneo o credenziale, segnare la
prova come non eseguita; la prova isolata non dimostra l'invio in produzione.

## Ripetere il collaudo WPF nelle VM QEMU di questo PC

Le VM impiegate nelle prove precedenti sono locali e facoltative: Windows 11
si trova in `/home/gianmarco/WebDev/.mantis-native-win11.FMeDC7`, Windows 10
in `/home/gianmarco/WebDev/.mantis-native-win10.5YQGKr`. La prima contiene
anche gli strumenti locali `sysroot`, la 2.0.6 installata e la fixture
sintetica `kit/reference.db`. Non aggiungere immagini disco, firmware, TPM,
credenziali o archivi delle VM al repository. Usare soltanto una VM ferma:
lo script crea un overlay del disco e copie separate di firmware e TPM.

Da Linux, con .NET 10, QEMU/KVM, OVMF e accesso a `/dev/kvm`, preparare un
supporto temporaneo con la build corrente e avviare un guest scollegato:

```bash
qa_base=/home/gianmarco/WebDev/.mantis-native-win11.FMeDC7
qa_work=$(mktemp -d /tmp/mantis-wpf-qa.XXXXXX)
mkdir -p "$qa_work/media"
dotnet publish src/Mantis.Desktop -c Release -r win-x64 --self-contained -o "$qa_work/media/payload"
cp "$qa_base/kit/reference.db" "$qa_work/media/reference.db"
cp windows/qa/swiss-wpf.ps1 windows/qa/run-swiss.cmd "$qa_work/media/"
"$qa_base/sysroot/usr/bin/genisoimage" -quiet -iso-level 3 -J -R -o "$qa_work/qa.iso" "$qa_work/media"
windows/qa/start-vm.sh "$qa_base" "$qa_work/qa.iso" "$qa_work/vm" "$qa_base/sysroot"
```

Per Windows 10 usare come primo argomento dello script la relativa cartella
VM, lasciando invariato il percorso `sysroot` degli strumenti. Lo script
stampa i socket locali VNC e monitor; collegare un client VNC compatibile con
socket Unix e accedere al profilo di test. Non pubblicare il socket in rete.
Nel guest chiudere eventuali istanze della nativa, quindi avviare
`run-swiss.cmd` dal supporto montato. La lettera del lettore può variare.
Il controllo usa una copia temporanea della fixture, ripristina la selezione
precedente dell'archivio e verifica dashboard, anagrafica, dimensione minima,
navigazione da tastiera, risultato Swiss, classifica e riapertura. Il suo
`PASS` non copre installer, PDF, timer, accessibilità completa o rating.

Per acquisire lo schermo dal monitor QEMU:

```bash
python3 - "$qa_work/vm/monitor.sock" "$qa_work/schermo.ppm" <<'PY'
import socket, sys, time
with socket.socket(socket.AF_UNIX) as vm:
    vm.connect(sys.argv[1])
    vm.recv(4096)
    vm.sendall(('screendump ' + sys.argv[2] + '\n').encode())
    time.sleep(1)
PY
```

Arrestare il guest dal menu Windows e attendere la terminazione di QEMU prima
che la cartella temporanea venga rimossa. Per il confronto visivo usare la
stessa risoluzione e la stessa scala, la 2.0.6 e la nativa con copie della
stessa fixture sintetica; confrontare dashboard, giocatori, tornei e relative
finestre. Annotare esplicitamente le schermate non verificate.
Il [rapporto del confronto](confronto-grafico/README.md) conserva le immagini
e i limiti dell'ultima esecuzione.

### Token rifiutato nella UI WPF

Con il bridge locale avviato sulla stessa macchina Windows e una build
`-p:MantisRatingTest=true`, chiudere ogni istanza della nativa ed eseguire:

```powershell
powershell -NoProfile -STA -ExecutionPolicy Bypass -File .\windows\qa\rating-wpf.ps1 `
    -Native 'C:\Mantis QA\rating-test\Mantis.Desktop.exe' -Fixture 'C:\Mantis QA\reference.db'
```

Il controllo richiede la fixture Swiss descritta sopra e il token sintetico
`test` del bridge. Usa il profilo separato di collaudo, conserva e ripristina
l'eventuale token di quel profilo, inserisce un token errato, lo sostituisce e
verifica il messaggio di pubblicazione. Non usare dati o token reali. Il test
non prova conflitti di revisione o invii sul servizio pubblico.

Per preparare la variante di riconciliazione, avviare il bridge con
`--conflict-once` e passare `-ConflictOnce` a `rating-wpf.ps1`. Il bridge
registra il primo invio autorizzato nel Worker sintetico, quindi risponde 409
con la revisione appena registrata; la UI deve chiedere conferma prima del
reinvio. La modalità è solo per dati sintetici e non riproduce il runtime
Cloudflare. Il bridge è stato verificato localmente (409 revisione 1, quindi
200 revisione 2); il percorso completo WPF con questa opzione resta da
collaudare su Windows.
