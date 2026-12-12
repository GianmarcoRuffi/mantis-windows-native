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
- [Console torneo 2.0.6](torneo-206.png): la nativa mantiene una disposizione
  diversa, con lista tornei e tabelle nella finestra principale e gestione in
  una finestra separata. La parità della disposizione non è ancora raggiunta.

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
non il runtime Cloudflare né il servizio pubblico; non copre token rifiutato,
conflitti o rettifiche dalla UI. La prova reale resta da eseguire.
