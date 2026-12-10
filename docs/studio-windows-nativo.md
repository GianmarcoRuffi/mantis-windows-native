# Studio di fattibilità: Mantis desktop Windows nativo

## Sintesi

Mantis 2.0 è già un’app desktop Windows, ma la sua interfaccia è una pagina web servita localmente: l’eseguibile WinForms avvia Node/Next e ospita la pagina in WebView2. Per renderla davvero nativa senza WebView, la strada meno rischiosa è migrare l’interfaccia a WPF mantenendo inizialmente il backend locale Node/Next. Questo eliminerebbe il motore WebView dall’app, ma non il processo Node né il relativo costo di memoria.

Una riscrittura completa in .NET potrebbe togliere anche Node, Next e Prisma, quindi ha il maggior potenziale di alleggerimento dei processi; richiede però di portare quasi tutte le schermate, le azioni, l’accesso SQLite, i PDF, i timer e le integrazioni. Non è possibile promettere un risparmio di RAM senza misure sul prodotto Windows. Il pacchetto di installazione, invece, è già misurabile: l’ultima release pubblica consultata, `v2.0.6`, distribuisce un installer di **421.748.606 byte** (circa **402 MiB**), che include il runtime WebView2 standalone per l’installazione offline. La dimensione dell’installer non è una misura della memoria usata durante l’esecuzione.

**Raccomandazione:** misurare prima la versione corrente su Windows e, se si decide di procedere, prototipare una UI WPF nativa mantenendo il backend e i dati esistenti. Valutare la riscrittura completa solo se le misure mostrano che anche Node/Next è un costo rilevante e il beneficio giustifica il porting. WPF è una candidata di partenza, non una scelta tecnica già validata.

## Stato attuale verificato nel repository

- [Launcher.cs](https://github.com/GianmarcoRuffi/mantis-clone/blob/main/windows/Launcher.cs) crea una finestra WinForms, avvia `node.exe start.mjs`, aspetta che il server locale sia pronto e naviga la WebView all’indirizzo loopback. Gestisce la chiusura ordinata del server; la finestra della classifica è un’altra WebView2.
- [start.mjs](https://github.com/GianmarcoRuffi/mantis-clone/blob/main/windows/start.mjs) avvia il server Next in modalità standalone e prepara il database. Il launcher Windows è quindi già separato dalla UI web, ma dipende dal processo Node per il server.
- [package.mjs](https://github.com/GianmarcoRuffi/mantis-clone/blob/main/windows/package.mjs) include `node.exe`, l’app Next standalone, i moduli Prisma necessari, le migrazioni e l’installer Evergreen Standalone x64 di WebView2. [setup.iss](https://github.com/GianmarcoRuffi/mantis-clone/blob/main/windows/setup.iss) installa quel runtime silenziosamente se necessario.
- La logica di dominio è in parte indipendente dalla UI: [standings.ts](https://github.com/GianmarcoRuffi/mantis-clone/blob/main/src/lib/standings.ts), [swiss-pairing.ts](https://github.com/GianmarcoRuffi/mantis-clone/blob/main/src/lib/swiss-pairing.ts) e [tournament-rules.ts](https://github.com/GianmarcoRuffi/mantis-clone/blob/main/src/lib/tournament-rules.ts) esportano funzioni TypeScript testabili. Portarle in C# richiederebbe comunque reimplementazione e confronto dei risultati; non sono assembly riutilizzabili direttamente da WPF.
- L’integrazione applicativa non è un’API neutrale: [actions.ts](https://github.com/GianmarcoRuffi/mantis-clone/blob/main/src/lib/actions.ts) è un modulo `use server`, usa Prisma e chiama API Next come `redirect` e `revalidatePath`. Un client WPF non può semplicemente richiamare le Server Actions: la variante ibrida richiede di definire endpoint locali espliciti o separare i servizi applicativi da Next.
- [schema.prisma](https://github.com/GianmarcoRuffi/mantis-clone/blob/main/prisma/schema.prisma) definisce l’archivio SQLite con giocatori, tornei, iscrizioni, incontri, classifiche, snapshot, recupero round, playoff e account staff. [database.mjs](https://github.com/GianmarcoRuffi/mantis-clone/blob/main/windows/database.mjs) verifica l’integrità, controlla nomi e checksum delle migrazioni Prisma e crea un backup verificato prima di applicare migrazioni.
- I PDF sono generati dal server tramite [tournament-pdf.ts](https://github.com/GianmarcoRuffi/mantis-clone/blob/main/src/lib/tournament-pdf.ts) e PDFKit; i timer dipendono da stato browser e audio in [tournament-timer-provider.tsx](https://github.com/GianmarcoRuffi/mantis-clone/blob/main/src/components/tournament-timer-provider.tsx). Non sono dettagli cosmetici: vanno inclusi nei test di parità.
- I flussi locali sono progettati per l’esecuzione offline. La consultazione/pubblicazione della classifica remota è invece una funzione di rete e non può operare senza Internet. Oggi la classifica si apre in una finestra in-app separata, comportamento da preservare o decidere esplicitamente in una UI nativa.

## Alternative

| Opzione | Cosa cambia | Offline e dati | Impatto probabile sulla memoria | Costo e rischio |
|---|---|---|---|---|
| **WPF nativo + backend Node/Next locale** | Sostituisce WebView e UI React con schermate WPF; espone al client un contratto locale esplicito, anziché invocare Server Actions direttamente. Mantiene per ora Node, Next, Prisma e SQL esistente. | I dati e le funzioni locali restano nel backend offline. Classifica e invio richiedono rete. | Elimina WebView2 dal processo applicativo, ma mantiene Node/Next. Risparmio possibile ma non misurato. | Migrazione UI importante; rischio più contenuto perché riusa parte del dominio e dell’accesso dati. È la via consigliata per un primo prototipo. |
| **WPF nativo + backend .NET/SQLite** | Riscrive UI e servizi applicativi in C#; può rimuovere WebView2, Node, Next e Prisma. Va portato anche il generatore PDF e la logica di aggiornamento del database. | Può conservare l’uso offline e il file SQLite, ma bisogna mantenere compatibilità con archivi e migrazioni esistenti. La classifica remota resta dipendente da Internet. | Ha il maggiore potenziale per ridurre i processi necessari. L’effetto reale dipende dal carico .NET e dalle schermate e va misurato. | Riscrittura estesa, alta probabilità di regressioni di regole, migrazioni e flussi; non consigliata come primo passo senza benchmark e prototipo. |
| **WinUI 3 nativo completo** | UI nativa moderna e backend da migrare come nell’opzione precedente. | Possibile funzionamento offline, con attenzione alle dipendenze del Windows App SDK. | Rimuove WebView e, se riscritta integralmente, anche Node; RAM da misurare, non deducibile dal framework. | Oltre alla migrazione, il Windows App SDK introduce opzioni e prerequisiti di deployment; non emerge un vantaggio per il requisito prioritario rispetto al prototipo WPF. |

Tauri o Electron che mantengono le pagine web non risolvono il requisito «senza WebView»: continuerebbero a usare un motore web e, se mantenessero il backend attuale, anche Node. Sono pertanto esclusi come scorciatoia per una riscrittura nativa.

## WPF e WinUI 3: conseguenze pratiche

Microsoft descrive WPF come framework UI Windows-only incluso nell’ecosistema .NET, con XAML, data binding e controlli desktop ([documentazione WPF](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/overview/)). Una distribuzione .NET self-contained può includere il runtime così da non dipendere da un .NET Runtime preinstallato ([modalità di pubblicazione .NET](https://learn.microsoft.com/en-us/dotnet/core/deploying/)); questo è compatibile con l’installazione offline, ma la dimensione va misurata sul prototipo.

WinUI 3 è l’alternativa con l’esperienza Windows più moderna, ma l’app unpackaged deve distribuire o installare il runtime Windows App SDK. Microsoft documenta anche il deployment self-contained: le dipendenze del framework vengono copiate accanto all’app e restano file separati; per essere completamente indipendente serve includere anche il runtime .NET ([deployment unpackaged](https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/deploy-unpackaged-apps), [deployment self-contained](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/self-contained-deploy/deploy-self-contained-apps)). L’installer grande non è un problema dichiarato dall’utente, ma questo aumenta la superficie di deployment e QA.

Per una migrazione .NET, `Microsoft.Data.Sqlite` è un provider ADO.NET leggero per SQLite ([documentazione](https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/)). Il provider non risolve da solo la compatibilità: occorre decidere come applicare le migrazioni attualmente gestite da Prisma e come conservare la cronologia `_prisma_migrations`. È essenziale non modificare o ricreare tabelle in modo incompatibile e continuare a fare backup verificati prima degli aggiornamenti.

## Percorso raccomandato

1. **Raccogliere una baseline Windows.** Avviare la release corrente e registrare versione di Windows, memoria del processo Mantis, `node.exe` e processi WebView2, sia a riposo dopo l’avvio sia durante un torneo rappresentativo. Rilevare anche il tempo di avvio. Usare lo stesso scenario per qualsiasi prototipo; non confrontare la memoria del solo processo host con quella dell’intero albero.
2. **Prototipare una sola sezione nativa WPF.** Non portare subito tutte le schermate. Scegliere un flusso locale rappresentativo, collegarlo a un endpoint locale documentato e verificare accesso al database, errori, riapertura archivio e funzionamento senza rete. L’endpoint deve restare limitato al loopback e non esporre operazioni oltre a quelle necessarie al client.
3. **Confrontare UX e misure.** Verificare che il prototipo non usi WebView; misurare gli stessi processi e gli stessi scenari della baseline. In questa fase la presenza di Node/Next va conteggiata: la UI nativa non equivale ancora alla rimozione del backend.
4. **Prendere una decisione go/no-go.** Se la UI nativa porta un beneficio misurabile sufficiente, valutare la migrazione progressiva. Se il backend Node resta il costo principale, stimare separatamente il porting dei servizi .NET e l’impatto su PDF e migrazioni, prima di approvarlo.

### Gate di parità per qualsiasi migrazione successiva

- Aprire un archivio creato dall’app corrente; conservare profili, tornei, incontri, snapshot e playoff.
- Eseguire migrazioni e verificare backup, integrità SQLite e possibilità di recupero in caso di errore.
- Eseguire i flussi offline principali: anagrafica, creazione torneo, iscrizioni, turni, risultati, classifica, annullamento/recupero e playoff.
- Confrontare in modo deterministico abbinamenti e classifiche usando i test esistenti, fra cui `npm run test:rules` e `npm run test:standings`.
- Verificare PDF di roster, abbinamenti, classifica e playoff; import/export catalogo e backup database.
- Verificare timer persistente durante la navigazione e l’audio a scadenza.
- Verificare separatamente classifica remota online, token e gestione degli errori; senza rete, le funzioni locali devono continuare a essere disponibili.
- Misurare memoria e avvio del prototipo sullo stesso PC e scenario della baseline; stabilire un criterio numerico solo dopo aver raccolto la baseline.

## Limiti dell’indagine

- Questo ambiente è Linux. È disponibile `dotnet`, ma non `powershell.exe`/`pwsh` e non un runtime Windows; non è stato possibile avviare Mantis Windows né misurare working set, memoria privata o tempi di avvio. **Non è quindi possibile quantificare quanto WPF o WinUI 3 ridurrebbero la RAM.**
- Il dato di 421.748.606 byte è la dimensione dell’installer della release pubblica `v2.0.6`, letta dai metadati GitHub; non è una misura di installazione, memoria o di una futura build .NET.
- Il confronto WPF/WinUI è architetturale e basato sulla documentazione Microsoft citata, non su prototipi compilati e misurati su Windows.
- Nessun file del repository è stato modificato e nessuna riscrittura è stata avviata.
