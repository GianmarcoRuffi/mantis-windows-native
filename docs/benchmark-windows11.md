# Confronto di avvio e memoria su Windows 11

Il prototipo WPF è diventato operativo in **2,7 s** di mediana, contro
**8,2 s** della 2.0.6. A riposo il picco campionato mediano di memoria
privata residente è stato **28,3 MiB** per WPF e **143,8 MiB** per la
2.0.6. In queste prove gli intervalli osservati a riposo erano disgiunti.
La misura riguarda il prototipo dello scenario Swiss.

- Windows 11 Enterprise LTSC Evaluation x64, build 26100. VM QEMU/KVM
  con 4 vCPU, 6 GiB di RAM, disco QCOW2 su SSD e rete disabilitata. Host
  Intel Core i7-1255U.
- Windows Native era il pacchetto del prototipo WPF .NET 10. SHA-256 dello
  ZIP `1b124215e62222375a2fc831729f03b84b477c4da020f9fd7b886f6d47ff4a29`.
  La 2.0.6 proveniva dall’[installer pubblico](https://github.com/GianmarcoRuffi/mantis-downloads/releases/tag/v2.0.6).
- Cinque prove alternate per versione, partendo ogni volta dalla stessa
  copia di un torneo Swiss sintetico al primo turno. SHA-256 del database
  `da2d06cd40c05170354bb43172db86fbf1481145c8df2b1bd294fcf4be8f7eb1`.
  Ogni prova ha incluso il riavvio successivo al salvataggio.
- La disponibilità è stata rilevata tramite UI Automation sulla lista tornei
  WPF e tramite DevTools sulla dashboard WebView2 della 2.0.6. Il tempo
  include il polling e, per la 2.0.6, la connessione DevTools. I profili
  WebView2 di test erano nuovi per ogni processo. Il guest è rimasto avviato
  tra le prove, con le cache del sistema operative.
- Il campionamento CIM ha raccolto `WorkingSetPrivate` e `PrivateBytes`
  per PID con pausa nominale di 350 ms oltre al tempo delle query. I picchi
  sotto sono somme dell’albero allo stesso istante, calcolate per prova.
  I valori tra parentesi indicano minimo e massimo. Le parentesi quadre
  indicano le prove con almeno un campione nella fase. [Contatori Microsoft](https://learn.microsoft.com/en-us/windows/win32/memory/memory-performance-information)

| Versione | Finestra operativa in secondi, mediana (min–max) | Prove |
| --- | ---: | ---: |
| Mantis 2.0.6 | 8.2 (4.3–32.4) | 5 |
| Prototipo WPF | 2.7 (1.9–2.9) | 5 |

| Fase | Privata residente 2.0.6 | Privata residente WPF | Private Bytes 2.0.6 | Private Bytes WPF |
| --- | ---: | ---: | ---: | ---: |
| Avvio | 136.2 (120.9–139.1) [5] | 25.7 (25.7–26.9) [4] | 226.3 (203.5–230.6) [5] | 36.2 (35.2–37.2) [4] |
| Riposo | 143.8 (126.7–150.3) [5] | 28.3 (26.6–34.2) [5] | 234.4 (206.9–239.3) [5] | 38.6 (37.2–41.7) [5] |
| Apertura torneo | 154.3 (145.5–156.4) [5] | 34.8 (34.6–39.3) [4] | 245.9 (226.8–246.5) [5] | 42.5 (42.0–45.8) [4] |
| Registrazione risultato | 166.2 (158.9–174.2) [5] | 38.8 (38.3–43.0) [5] | 252.9 (244.8–259.0) [5] | 48.5 (46.6–50.9) [5] |
| Classifica | 172.2 (157.5–174.2) [5] | 42.9 (42.8–43.2) [5] | 257.4 (243.3–259.6) [5] | 51.1 (50.1–51.3) [5] |
| Riapertura | 153.9 (150.4–155.0) [5] | 35.1 (33.3–35.3) [5] | 243.0 (239.4–245.3) [5] | 43.4 (43.1–44.7) [5] |

| Processo | PID distinti | Massimo privata residente MiB | Massimo Private Bytes MiB |
| --- | ---: | ---: | ---: |
| `Mantis.Desktop.exe` | 10 | 43.2 | 51.3 |
| `Mantis.exe` | 10 | 12.3 | 16.3 |
| `conhost.exe` | 10 | 0.8 | 1.2 |
| `msedgewebview2.exe` | 57 | 39.5 | 51.6 |
| `node.exe` | 10 | 80.4 | 125.2 |

I [marcatori delle fasi](benchmark-windows11/stages.csv) e i
[campioni per PID](benchmark-windows11/samples.csv) consentono il ricalcolo
con [summarize.py](../windows/bench/summarize.py). La prima prova interrotta
durante il debug dell’automazione è esclusa dai CSV consegnati.

## Riproduzione

Preparare in una VM scollegata la fixture sintetica, il publish del
prototipo nella directory `win-x64` e l’installer 2.0.6 come
`SETUP.EXE`. Collocare questi tre elementi nello stesso supporto e usare
`reference.db` come nome della fixture. La cartella degli script ospita
`node_modules/playwright-core` copiato dal checkout 2.0.6. Dal profilo
Windows di collaudo eseguire:

```powershell
powershell -NoProfile -STA -File .\windows\bench\benchmark.ps1 -Media F:\
```

Gli output sono `C:\Mantis QA\stages.csv` e
`C:\Mantis QA\samples.csv`. Il benchmark è destinato a un profilo
Windows dedicato, con archivi sostituibili a ogni prova.
