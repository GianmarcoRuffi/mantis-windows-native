# Mantis Native: piano di parità con la 2.0.6

> Per chi esegue: usare `superpowers:executing-plans` per completare e verificare i punti in sequenza. Non creare commit o release senza richiesta esplicita.

**Obiettivo:** rendere la versione Windows nativa graficamente e funzionalmente il più possibile uguale a Mantis desktop 2.0.6 e dimostrarlo con prove Windows ripetibili.

**Architettura:** WPF/.NET 10 senza WebView, backend .NET/SQLite nello stesso processo; `mantis-clone` v2.0.6 è il riferimento. Funzioni locali offline; classifica remota via HTTP Bearer. Fonti normative: `AGENTS.md`, `.agents/CONTEXT.md`, `docs/PLAN.md` e sezioni pertinenti di `../mantis-clone/docs/agenti/torneo.md`, `rating.md`, `windows.md`.

## Stato al passaggio

- Repository: `/home/gianmarco/WebDev/mantis-windows-native`, branch `grafica-mantis-e-collaudo-rating`, ultimo commit osservato `37c7415`. Eseguire `git status --short` prima di intervenire: esistono modifiche non committate a documentazione, bridge rating e strumenti di collaudo; preservarle e controllarle, senza reset o commit automatici. `mantis-clone` è solo riferimento, non modificarlo.
- Logo, icona, palette verde, dashboard e anagrafica sono stati avvicinati alla 2.0.6. La console torneo ora ha PDF in alto e risultati a destra, ma conserva lista laterale e gestione in finestra separata. Il confronto visivo e le immagini sono in `docs/confronto-grafico/README.md`: non confondere somiglianza con parità totale.
- `windows/qa/swiss-wpf.ps1` ha passato su VM Windows 10 e 11 dashboard, anagrafica, dimensione minima, scelta torneo, risultato Swiss, classifica e riapertura, inclusa la console aggiornata. `dotnet test -c Release` ha passato 73 test; uno richiede il Worker locale ed era saltato nel normale run. I precedenti PASS di installer, timer, PDF e interscambio sono storici: ripeterli sulla build finale.
- Su Windows 11 la build isolata ha pubblicato a un Worker locale sintetico; `windows/qa/rating-wpf.ps1` ha verificato token rifiutato, sostituzione e invio riuscito. Il client .NET ha verificato retry/conflitto con mock; il bridge `tools/rating-fixture-server.mjs --conflict-once` ha restituito 409 revisione 1 e poi 200 revisione 2 in una prova HTTP locale. **Il conflitto dalla UI Windows e l'invio pubblico reale non sono ancora verificati.**
- Le VM QEMU/KVM locali e le istruzioni di avvio con overlay, firmware e TPM separati sono in `AGENTS.md` e `docs/collaudo-prototipo.md`. Alla sospensione, la VM Windows 11 per il conflitto era ferma all'avvio e una VM Windows 10 alternativa era stata avviata: controllare processi/socket attuali prima di aspettare o avviare altre VM. I percorsi sotto `/tmp` sono effimeri.

## Vincoli e metodo

- Prima di cambiare progetti o API .NET, consultare le guide aggiornate degli strumenti pertinenti. Usare `rg` e leggere solo sezioni necessarie; filtrare output voluminosi. Non leggere o stampare credenziali, archivi personali o dati sensibili. Non copiare database, credenziali o binari legacy; usare fixture sintetiche e copie verificate.
- Proteggere archivi e compatibilità 2.0.6; nessuna modifica a schema/migrazioni senza piano esplicito di backup, compatibilità e recupero. Nessuna WebView nella nativa. Non modificare la classifica pubblica con dati di test.
- Conservare differenze e risultati reali nel rapporto, indicando build, sistema, fixture, scala e limiti. Un test su Linux o mock non dimostra l'esito della UI Windows o di produzione.

## Attività

### 1. Completare il confronto visivo e correggere le differenze

- [ ] Rileggere il rapporto e confrontare nelle VM, con stessa fixture, risoluzione e scala, le schermate non ancora confrontate: lista e dettaglio torneo, iscritti, abbinamenti, classifica, modifica risultati, playoff, timer, classifica generale e dialoghi. Acquisire solo dati sintetici.
- [ ] Per ogni differenza verificata, avvicinare struttura, colori, icona, tipografia, etichette e comportamento alla 2.0.6 con controlli WPF, mantenendo tutte le azioni e l'accessibilità da tastiera. Verificare finestra minima, ridimensionamento e scala Windows; documentare ciò che resta diverso e perché.
- [ ] Dopo ogni cambiamento significativo eseguire build e prova mirata; eseguire `dotnet publish src/Mantis.Desktop -c Release -r win-x64 --self-contained -o <cartella-temporanea>` e `windows/qa/swiss-wpf.ps1` nelle VM Windows 10 e 11. Atteso: PASS senza perdita dei flussi già verificati.

### 2. Completare la verifica rating attraverso la UI

- [ ] Usare `docs/collaudo-prototipo.md`, `windows/qa/rating-wpf.ps1` e `tools/rating-fixture-server.mjs`; build dedicata `-p:MantisRatingTest=true`, profilo separato e servizio su loopback. Ripetere token errato, sostituzione, retry e ricevuta su Windows.
- [ ] Provare `--conflict-once` sul bridge insieme a `-ConflictOnce` nel test WPF: accertare messaggio di conflitto, assenza di reinvio prima della conferma esplicita e successo dopo conferma sulla revisione corretta. Verificare annullamento della conferma, rete assente e persistenza/retry dello stesso payload. L'opzione conflitto è preparata ma non ancora verificata nella UI; correggere test o implementazione secondo le evidenze.
- [ ] Solo dopo i test isolati, eseguire un invio pubblico con un torneo reale chiuso e token autorizzato dell'organizzatore, verificando ricevuta e classifica. Non chiedere né registrare il token in chat, log o repository. Se mancano torneo o credenziale, segnare la prova come bloccata e non dichiarare parità di produzione.

### 3. Gate funzionale e documentazione finale

- [ ] Sulla stessa build candidata, collaudare offline su Windows 10 e 11: archivio e round trip 2.0.6, anagrafica, iscrizioni/drop, Swiss automatico e manuale, correzioni/undo/recupero, eliminazione e Top 8, PDF, timer e audio. Eseguire separatamente classifica e pubblicazione online. Usare copie di fixture e documentare ogni scenario non superato o non eseguito.
- [ ] Eseguire `dotnet test -c Release --nologo`, il test rating isolato secondo `docs/collaudo-prototipo.md`, `git diff --check` e revisione del diff completo, inclusi file non tracciati. Collaudare installer offline su entrambe le versioni Windows secondo `windows/test-install.ps1` e i gate in `docs/PLAN.md`; distinguere nuovi esiti da quelli storici.
- [ ] Aggiornare `docs/confronto-grafico/README.md` e `docs/collaudo-prototipo.md` con screenshot sintetici, esiti e scostamenti. Dichiarare completata la parità solo quando tutti i punti richiesti sono verificati; altrimenti riportare precisamente ciò che resta aperto.

## Avvio rapido nuova sessione

Aprire `mantis-windows-native` e chiedere: «Leggi `AGENTS.md` e `docs/superpowers/plans/2026-12-13-parita-mantis-desktop.md`, verifica lo stato del worktree e continua dal primo punto incompleto, preservando le modifiche esistenti».
