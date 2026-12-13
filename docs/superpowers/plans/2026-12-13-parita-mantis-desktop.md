# Mantis Native: piano di parità con la 2.0.6

> Per chi esegue: usare `superpowers:executing-plans` per completare e verificare i punti in sequenza. Non creare commit o release senza richiesta esplicita.

**Obiettivo:** rendere la versione Windows nativa graficamente e funzionalmente il più possibile uguale a Mantis desktop 2.0.6 e dimostrarlo con prove Windows ripetibili.

**Architettura:** WPF/.NET 10 senza WebView, backend .NET/SQLite nello stesso processo; `mantis-clone` v2.0.6 è il riferimento. Funzioni locali offline; classifica remota via HTTP Bearer. Fonti normative: `AGENTS.md`, `.agents/CONTEXT.md`, `docs/PLAN.md` e sezioni pertinenti di `../mantis-clone/docs/agenti/torneo.md`, `rating.md`, `windows.md`.

## Stato al passaggio

- Stato verificato il 13-12-2026: repository `/home/gianmarco/WebDev/mantis-windows-native`, branch `grafica-mantis-e-collaudo-rating`, HEAD `477ac65`. Preservare le modifiche locali in `docs/confronto-grafico/README.md`, `docs/superpowers/plans/2026-12-13-parita-mantis-desktop.md` e `windows/qa/result-correction-wpf.ps1`; non fare reset, commit, push o release. `mantis-clone` è solo riferimento.
- Parità manual pairing: implementazione WPF e screenshot sono aggiornati. `manual-pairing-wpf.ps1` e `swiss-wpf.ps1` hanno passato offline su Windows 10 build 19044 e Windows 11 build 26100 a 1280×800. SHA-256 candidato: `Mantis.Desktop.exe` `2ad647c567dac46177bb8845de5593ee88540ccb83ad27ba8201a929e4bba483`; `Mantis.Desktop.dll` `ad5dfb50e083865e096e7dc6d3fbaef650e2593310f62a0b237a677be3c8c098`. Le schermate legacy e native sono di round diversi: il confronto è solo strutturale, non di stato equivalente. Restano differenze di chrome WPF e overlay.
- Suite .NET Release: 74 passati, 2 saltati perché richiedono il Worker locale; `git diff --check` passato. La verifica UI manuale pairing non copre ancora il solo uso da tastiera.
- Rating: test UI isolati di token rifiutato/sostituzione, invio e conflitto con conferma esplicita passati su Windows 11 e Worker sintetico. Retry/persistenza UI durante indisponibilità rete non verificati. Nessun invio pubblico: richiede torneo reale chiuso e token autorizzato dell'organizzatore.
- Installer: install/reinstall/disinstallazione offline passarono su Windows 10 e 11 con una build precedente. Ripetere sulla build candidata corrente. La matrice funzionale di sezione 3 e la revisione finale del diff restano aperte.
- Runner WPF correzione/undo: `windows/qa/result-correction-wpf.ps1` ha prodotto PASS su Windows 11 build 26100 e Windows 10 build 19044 con fixture sintetica offline. La causa del blocco era nel test harness: `ENTER` sulla ComboBox chiudeva il dialogo via pulsante predefinito prima della verifica; inoltre il polling dopo il refresh del torneo dereferenziava `MatchesGrid` mentre era temporaneamente assente. Rimossi l'Enter spurio e il controllo UIA fragile, aggiunto polling null-safe. La versione finale è stata verificata su Windows 10; il flusso completo su Windows 11 era già PASS prima dell'ultima protezione del polling. Tutti gli overlay task-owned sono stati spenti; non interrompere la VM preesistente PID 21625 (`/tmp/mantis-conflict-check`). Il runner valida la UI, non prova un difetto nella logica di produzione.
- Per dettagli cronologici, risultati intermedi e ruling vedere il ledger locale ignorato da Git: `.superpowers/sdd/2026-12-13-parita-mantis-desktop/progress.md`. Il ledger è parte del contesto di ripresa e va aggiornato insieme a questo riepilogo.

## Vincoli e metodo

- Prima di cambiare progetti o API .NET, consultare le guide aggiornate degli strumenti pertinenti. Usare `rg` e leggere solo sezioni necessarie; filtrare output voluminosi. Non leggere o stampare credenziali, archivi personali o dati sensibili. Non copiare database, credenziali o binari legacy; usare fixture sintetiche e copie verificate.
- Proteggere archivi e compatibilità 2.0.6; nessuna modifica a schema/migrazioni senza piano esplicito di backup, compatibilità e recupero. Nessuna WebView nella nativa. Non modificare la classifica pubblica con dati di test.
- Conservare differenze e risultati reali nel rapporto, indicando build, sistema, fixture, scala e limiti. Un test su Linux o mock non dimostra l'esito della UI Windows o di produzione.

## Attività

### 1. Completare il confronto visivo e correggere le differenze

- [ ] Rileggere il rapporto e confrontare nelle VM, con stessa fixture, risoluzione e scala, le schermate ancora aperte: iscritti/drop, correzione/undo, playoff/Top 8, timer a scadenza/audio, scala alternativa e dialoghi. Il manual pairing è stato confrontato solo strutturalmente (round non equivalente); acquisire solo dati sintetici.
- [ ] Per ogni differenza verificata, avvicinare struttura, colori, icona, tipografia, etichette e comportamento alla 2.0.6 con controlli WPF, mantenendo tutte le azioni e l'accessibilità da tastiera. Verificare finestra minima, ridimensionamento e scala Windows; documentare ciò che resta diverso e perché.
- [ ] Dopo ogni cambiamento significativo eseguire build e prova mirata; eseguire `dotnet publish src/Mantis.Desktop -c Release -r win-x64 --self-contained -o <cartella-temporanea>` e `windows/qa/swiss-wpf.ps1` nelle VM Windows 10 e 11. Atteso: PASS senza perdita dei flussi già verificati.

### 2. Completare la verifica rating attraverso la UI

- [x] Su Windows 11, con profilo e Worker sintetici isolati, verificati token errato, sostituzione e invio riuscito; `--conflict-once` + `-ConflictOnce` verificano conflitto, annullamento/conferma esplicita, ricevuta alla revisione successiva. Dettagli nel ledger.
- [ ] Verificare ancora retry e persistenza UI durante outage/rete assente e stesso payload; i test core o mock non sostituiscono la prova UI Windows.
- [ ] Solo dopo i test isolati, eseguire un invio pubblico con un torneo reale chiuso e token autorizzato dell'organizzatore, verificando ricevuta e classifica. Non chiedere né registrare il token in chat, log o repository. Se mancano torneo o credenziale, segnare la prova come bloccata e non dichiarare parità di produzione.

### 3. Gate funzionale e documentazione finale

- [ ] Sulla stessa build candidata, collaudare offline su Windows 10 e 11: archivio e round trip 2.0.6, anagrafica, iscrizioni/drop, Swiss automatico e manuale, correzioni/undo/recupero, eliminazione e Top 8, PDF, timer e audio. Eseguire separatamente classifica e pubblicazione online. Usare copie di fixture e documentare ogni scenario non superato o non eseguito.
- [ ] Eseguire `dotnet test -c Release --nologo`, il test rating isolato secondo `docs/collaudo-prototipo.md`, `git diff --check` e revisione del diff completo, inclusi file non tracciati. Collaudare installer offline su entrambe le versioni Windows secondo `windows/test-install.ps1` e i gate in `docs/PLAN.md`; distinguere nuovi esiti da quelli storici.
- [ ] Aggiornare `docs/confronto-grafico/README.md` e `docs/collaudo-prototipo.md` con screenshot sintetici, esiti e scostamenti. Dichiarare completata la parità solo quando tutti i punti richiesti sono verificati; altrimenti riportare precisamente ciò che resta aperto.

## Avvio rapido nuova sessione

1. Aprire `/home/gianmarco/WebDev/mantis-windows-native`; leggere `AGENTS.md`, questo piano e `.superpowers/sdd/2026-12-13-parita-mantis-desktop/progress.md`.
2. Verificare `git status --short --branch` e non scartare né incorporare automaticamente le modifiche preesistenti. Non modificare `mantis-clone`; non fare commit, push o release.
3. Il runner correzione/undo è stato verificato su overlay Windows 11 e 10; la versione finale ha PASS su Windows 10. Proseguire con le voci non spuntate della sezione 1; successivamente sezione 2 (outage rating) e sezione 3 (matrice finale e installer aggiornato).
4. Usare solo fixture sintetiche e VM overlay. Annotare nel ledger test, esito ed eventuali ruling; aggiornare i report solo con risultati osservati. La prova pubblica rating resta condizionata a torneo reale chiuso e token autorizzato.

Prompt di ripresa: «Leggi `AGENTS.md`, `docs/superpowers/plans/2026-12-13-parita-mantis-desktop.md` e il ledger indicato. Verifica worktree e VM, poi continua dal prossimo punto incompleto senza perdere le modifiche esistenti».
