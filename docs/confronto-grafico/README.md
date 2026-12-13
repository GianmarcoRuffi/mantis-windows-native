# Confronto grafico su Windows

Prova del 13 dicembre 2026 su Windows 11 Enterprise LTSC Evaluation build
26100, VM QEMU/KVM senza rete, schermo 1280 × 800. Le schermate usano un
archivio sintetico con quattro giocatori e un torneo. Il riferimento è Mantis
2.0.6; le immagini mostrano le finestre effettivamente aperte nella VM.

- Dashboard: [2.0.6](dashboard-206.png) e [nativa](dashboard-native.png),
  entrambe massimizzate. Logo, barra verde, schede, conteggi e azioni rapide
  sono simili; restano differenze di tipografia, spaziatura e navigazione.
- Giocatori: [2.0.6](giocatori-206.png) e [nativa](giocatori-native.png).
  La nativa riprende intestazione, ricerca e colonne, ma usa una finestra
  separata e controlli WPF, mentre la 2.0.6 usa una pagina integrata.
- Console torneo: [2.0.6](torneo-206.png) e [nativa aggiornata](torneo-native-nomi-corretti.png).
  La nativa affianca alle tabelle il pannello dei risultati e dispone i PDF
  sopra gli incontri. Conserva una lista laterale e una finestra separata per
  la gestione: la disposizione resta diversa dalla 2.0.6. I nomi mostrati
  sono ora `Test Alfa` e `Test Delta`, nello stesso ordine del riferimento.
  [La prima cattura nativa](torneo-native.png) precede questa correzione e
  resta conservata come confronto storico.

Il controllo `windows/qa/swiss-wpf.ps1` ha restituito PASS su Windows 11 e
Windows 10 Enterprise LTSC Evaluation build 19044: conteggi della dashboard,
apertura anagrafica, navigazione alla dimensione minima, scelta del torneo da
tastiera, registrazione del risultato, classifica e riapertura. Le immagini
non attestano il collaudo di tutte le schermate, delle altre scale video,
dell'installer o dell'invio rating dalla UI Windows. La prova reale del rating
richiede ancora un torneo e un token autorizzati; non è stata eseguita.

Nella stessa VM Windows 11 è stata eseguita anche una prova separata della
build di collaudo con profilo dedicato e Worker 2.0.6 in memoria su loopback:
dopo aver chiuso il torneo sintetico, la UI WPF ha accettato il token sintetico
e mostrato «Risultati pubblicati». La prova usa il bridge locale del Worker,
non il runtime Cloudflare né il servizio pubblico; non copre conflitti o rettifiche dalla UI. La prova reale resta da eseguire.

La console aggiornata è stata ricollaudata su Windows 10 e Windows 11 con `swiss-wpf.ps1`: risultato, classifica e riapertura PASS anche alla dimensione minima.

La build Release `win-x64` con SHA-256
`1cce7dd733302ac29fe3fdf0f4b74398bb1c28df31a8fc2fc6124183bb4491f6` ha
superato nuovamente `swiss-wpf.ps1` su overlay isolati di Windows 10
Enterprise LTSC Evaluation build 19044 e Windows 11 Enterprise LTSC
Evaluation build 26100. Il controllo ha verificato l'ordine `Test Delta`
negli incontri e nella classifica dopo registrazione e riapertura. Restano
da confrontare le schermate playoff, timer, classifica generale e i dialoghi
di modifica/risultato alla stessa scala; la classifica generale legacy non è
disponibile offline.

Il test di integrazione `PublishesToIsolatedWorkerWhenRequested` è stato
ripetuto sul client .NET: il Worker locale ha rifiutato il token errato,
accettato quello sintetico e restituito la ricevuta. Questa verifica non
sostituisce il collaudo dei dialoghi di errore nella UI Windows.

Il controllo `windows/qa/rating-wpf.ps1` ha inoltre verificato su Windows 11 il rifiuto di un token sintetico, la sua sostituzione e il successivo invio riuscito al Worker isolato.
