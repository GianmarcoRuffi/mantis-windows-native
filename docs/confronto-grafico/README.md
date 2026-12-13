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
- Lista tornei: [2.0.6](tornei-lista-206.png) e [nativa](tornei-lista-nativa-tabella.png),
  entrambe massimizzate a 1280 × 800 con la fixture sintetica. La nativa ora
  presenta le colonne nome, tipo, stato, round e azioni; il badge `ACTIVE` è
  compatto. Restano differenze WPF di tipografia e spaziatura. Una prova UI
  successiva con 26 tornei sintetici ha verificato paginazione da 25 voci,
  **Gestisci**, **Elimina**, annullamento della conferma e rimozione della
  voce sintetica; la schermata nativa qui sopra precede gli ultimi controlli,
  quindi non ne documenta ancora l'aspetto visivo. `tornei-lista-nativa.png`
  è una cattura storica della console torneo, non della lista corrente.
- Timer in corso: [2.0.6](timer-206.png) e [nativa integrata](timer-nativa-integrata.png).
  Entrambe mostrano un conto alla rovescia ampio e un ritorno al torneo. La
  nativa ora sostituisce la console con una pagina timer integrata; durata e
  comandi sono disposti sotto il conto. La UI Automation verifica avvio,
  continuità dopo il ritorno e riapertura. `timer-nativa.png` resta la
  schermata storica del dialogo precedente.
- Classifica generale offline: [2.0.6](classifica-generale-206-offline.png)
  e [nativa](classifica-generale-nativa-offline.png). A parità di rete
  disabilitata, il riferimento mostra la pagina offline di Edge
  `ERR_INTERNET_DISCONNECTED`, mentre la nativa mostra una tabella vuota con
  il messaggio localizzato di indisponibilità e l'azione di ricerca/riprova.
- Registrazione risultato: [conferma WPF](dialogo-risultato-nativa.png) e
  [risultato e classifica](turno-risultato-nativa.png). Il dialogo WPF nomina
  il vincitore; dopo conferma gli abbinamenti mostrano `1–0` e `0–1` e la
  classifica del turno riporta `Test Alfa` e `Test Delta` con un punto.
- Abbinamenti manuali: [Mantis 2.0.6 al round 2](abbinamenti-manuali-206-round2.png)
  e [nativa al round 1](abbinamenti-manuali-nativa-round1.png), entrambe a
  1280 × 800. La nativa ora usa le tre colonne, separatori tra le righe, un
  messaggio per la lista vuota e mantiene disponibile **Svuota selezione**;
  la finestra standard WPF conserva la propria barra del titolo. Gli stati
  non sono equivalenti: il confronto riguarda la struttura, non gli avversari
  o il round.

La build Release `win-x64` con SHA-256
`2ad647c567dac46177bb8845de5593ee88540ccb83ad27ba8201a929e4bba483` ha
superato `swiss-wpf.ps1` su overlay isolati di Windows 10
Enterprise LTSC Evaluation build 19044 e Windows 11 Enterprise LTSC
Evaluation build 26100. Il controllo ha verificato dashboard, anagrafica,
dimensione minima, scelta torneo da tastiera, apertura della classifica
generale con `Alt+G`, ordine `Test Delta` negli incontri e nella classifica
dopo registrazione e riapertura. La correzione dell'access key duplicato
è stata verificata in entrambi i guest.

Il controllo rating WPF è stato ripetuto su Windows 11 Enterprise LTSC
Evaluation build 26100 con un guest isolato e un bridge Worker sintetico
accessibile solo al test. Il bridge ha restituito un conflitto monouso;
la UI ha annullato la prima richiesta senza reinviare, ha mostrato ancora il
conflitto, quindi ha richiesto conferma esplicita, pubblicato alla revisione
2 e riaperto il torneo. Token errato/sostituito, conflitto, annullamento,
conferma e ricevuta: PASS. Il test .NET separato ha verificato lo stesso
contratto col Worker reale della fixture 2.0.6. Questo non prova un invio
pubblico, il retry offline completo dalla UI o la parità del runtime
Cloudflare.

La suite Release corrente ha passato 74 test e ne ha saltati 2, entrambi
legati al Worker locale. I due test d'integrazione sono stati eseguiti
separatamente: invio normale con il bridge standard e riconciliazione con
`--conflict-once`, entrambi PASS.

Il flusso degli abbinamenti manuali ha superato la regressione UI Automation
su Windows 10 e 11; il test non copre ancora l'intero flusso da tastiera.
La verifica ripresa il 13 dicembre 2026 ha ricompilato HEAD
`477ac65` con EXE SHA-256 `4acb6862fccbc4a9647f30334b95e8066014ba7908625c4b7d4ea9da9d17a79e`
e DLL SHA-256 `fd4b005c3867f7dece08dcfa0bcebaf2eb3aa4ebc055a4cc85a11ab1e6ace276`.
Il runner WPF di correzione/undo ha prodotto PASS con fixture sintetica
offline su Windows 11 build 26100; la versione finale, con polling della
griglia dopo il refresh del torneo, ha prodotto PASS su Windows 10 build 19044.
Il primo blocco era nel test harness: `ENTER` sulla ComboBox selezionava Test
Beta ma attivava anche il pulsante predefinito `_Conferma`, chiudendo il
dialogo prima della verifica della selezione. Rimosso `ENTER`; dopo l’undo il
runner attende ora che `MatchesGrid` sia nuovamente disponibile. La fixture
`reference.db` è sintetica (SHA-256
`da2d06cd40c05170354bb43172db86fbf1481145c8df2b1bd294fcf4be8f7eb1`).
Il confronto visivo resta parziale: non attesta iscrizioni/drop, parità grafica
dei dialoghi di correzione/undo, playoff/Top 8, limite e audio del timer, scale
Windows diverse o retry offline dalla UI. L'installer è stato verificato
separatamente offline su Windows 10 e Windows 11 con un candidato precedente;
dettagli e checksum sono in
[collaudo-prototipo.md](../collaudo-prototipo.md). Non è stato prodotto un
torneo a otto giocatori per la prova Top 8; la classifica generale 2.0.6 non
funziona offline. Le immagini documentano gli scostamenti misurati, ma non
dimostrano parità completa.
