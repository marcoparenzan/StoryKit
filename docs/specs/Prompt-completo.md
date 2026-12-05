# Prompt di sviluppo — Editor di presentazioni e storie visuali

Versione consolidata — 28 novembre 2026.
Questo documento integra il punto di partenza ispirato a PowerPoint e tutte le varianti concordate. Le decisioni più recenti sostituiscono quelle iniziali incompatibili.

## Obiettivo

Sei un software architect e sviluppatore esperto in .NET, C#, Blazor e applicazioni di editing visuale. Progetta e sviluppa un programma per creare presentazioni e storie visuali. Parti dalle operazioni di PowerPoint, ma realizza un documento visuale programmabile: oggetti con significato semantico, dimensioni individuali delle slide, composizione di pagine simili a tavole a fumetti, animazioni, scripting e controllo completo mediante chat AI.

Non introdurre ancora un modello specializzato per personaggi, trame, balloon o capitoli narrativi. La base deve permettere successive estensioni.

## 1. Tecnologie e architettura

Usa .NET, C# e Blazor. Supporta sia Blazor Server nel browser sia Blazor Hybrid in un host desktop .NET MAUI con BlazorWebView.

Condividi modello, logica applicativa e componenti dell'editor mediante librerie comuni e Razor Class Library. Isola accesso ai file, finestre, acquisizione audio e servizi dipendenti dall'ambiente.

Separa modello del documento, comandi di modifica, rendering, impaginazione, riproduzione, scripting, integrazione AI e conversione dei formati. Il modello deve essere indipendente da Blazor, provider AI e PPTX.

Usa JS interop quando necessario per input del browser, misure tipografiche e interazioni visuali. Mantieni modello e logica applicativa in C#. Tutte le viste e le esportazioni devono condividere le stesse regole geometriche e tipografiche.

## 2. Formato nativo XML: cartella o ZIP

Il documento nativo è una cartella con un file XML principale e risorse associate: immagini, eventuali font distribuibili, media e file di codice. La stessa struttura può essere salvata e aperta come ZIP. Cartella e ZIP sono due rappresentazioni equivalenti del medesimo documento.

L'XML è la fonte autorevole della struttura. Non usare un formato binario opaco o un database come unica rappresentazione. Conserva nel formato nativo tutte le funzionalità: sezioni, slide, oggetti, semantica, descrizioni, note, stili, regole, impaginazione, script e animazioni.

Usa identificativi stabili, percorsi relativi, versione esplicita del formato, validazione strutturale e migrazioni tra versioni. Salvataggio e riapertura non devono perdere informazioni. Le risorse devono rimanere risolvibili sia nella cartella sia nell'archivio. Codice e credenziali sono distinti: le credenziali non appartengono al documento.

## 3. Gestione del documento

Consenti creazione, apertura, salvataggio, modifica del titolo, aggiunta, duplicazione, eliminazione e riordino delle slide. Organizza le slide in sezioni. Tieni traccia delle modifiche non salvate e chiedi conferma prima di abbandonarle.

Supporta annulla e ripristina. Una trasformazione composta, anche generata dall'AI o da uno script, deve poter essere annullata come singola operazione logica.

Ogni slide contiene identificativo, titolo, dimensioni proprie, oggetti visuali, sfondo, impostazioni del bordo, descrizione e note aggiuntive. Il documento contiene stili condivisi, risorse, regole e configurazioni di presentazione e impaginazione.

## 4. Tre livelli geometrici indipendenti

Distingui:

- Superficie della slide: spazio interno nel quale sono posizionati gli oggetti.
- Schermo di presentazione: area che mostra una slide alla volta.
- Pagina: superficie che raccoglie una o più slide per composizione e PDF.

Ogni slide può essere orizzontale, quadrata, verticale, molto stretta e verticale oppure personalizzata. Il documento può definire un formato predefinito per le nuove slide, senza imporlo alle esistenti.

Usa coordinate del documento indipendenti dai pixel dello schermo. Distingui dimensioni interne della slide e dimensioni occupate nell'impaginazione. Ingrandire una vignetta nella pagina non deve cambiare coordinate interne e proporzioni della slide.

Quando cambiano le proporzioni della superficie, proponi una dialog per mantenere il contenuto, adattarlo proporzionalmente o richiedere una ricomposizione all'AI. Cambiare la pagina non cambia automaticamente le slide.

## 5. Editor della singola slide

Realizza un editor con area centrale, miniature di navigazione, barra degli strumenti, zoom e adattamento allo spazio disponibile. Consenti selezione, trascinamento e ridimensionamento diretti.

Supporta testi, immagini, forme geometriche, linee, frecce, gruppi e blocchi di codice. Fornisci posizione, dimensioni, rotazione, sovrapposizione, opacità, riempimento e bordo dove applicabili.

Consenti selezione multipla, copia, taglia, incolla, duplicazione, eliminazione, allineamento, distribuzione, raggruppamento e separazione. Prevedi guide di allineamento e aggancio. I controlli di editing non devono comparire in presentazione o nelle esportazioni.

Gli oggetti creati dall'AI devono essere modificabili come quelli manuali. Un'immagine generata resta un'immagine; testi e forme della composizione devono restare oggetti separati quando possibile.

## 6. Testo, font e stili

Supporta famiglia, dimensione, grassetto, corsivo, sottolineato, colore, formattazione differenziata nella stessa casella, allineamento orizzontale e verticale, elenchi, interlinea e spaziatura dei paragrafi.

Prevedi palette e stili condivisi per testi, forme, sfondi e bordi, con modifiche locali. Gestisci font mancanti e sostituzioni, considerando le differenze tra browser, desktop ed esportazione. I font sono proprietà tipografiche ed eventualmente risorse associate.

## 7. Libreria grafica e semantica

Realizza una libreria grafica indipendente dall'interfaccia, utilizzabile da editor, comandi AI e script anche senza aprire l'editor.

Distingui come un oggetto viene disegnato da cosa rappresenta. Ogni oggetto può avere tipo visuale, ruolo funzionale, livello gerarchico, descrizione semantica, tag e relazioni.

Esempi di ruoli: titolo, sottotitolo, corpo, didascalia, spiegazione, esempio di codice. Un testo può spiegare uno specifico blocco di codice. Consenti ricerche per ruolo, tipo, linguaggio, tag, slide e sezione. L'AI può proporre metadati mancanti, che devono essere salvati e modificabili.

## 8. Prompt e regole invece di template rigidi

Non rendere obbligatorio un template o un layout predefinito. Favorisci istruzioni applicabili agli oggetti attraverso la loro semantica.

Esempio: «Metti tutti i titoli in alto a sinistra; nelle slide con codice, colloca il codice a destra e la spiegazione a sinistra. Usa un font monospaziato per il codice e margini proporzionati alla slide».

Salva istruzioni riutilizzabili applicabili a slide, sezioni o intero documento. Distingui prompt dell'utente, regole strutturate o script prodotti, e risultato effettivo salvato negli oggetti.

Dopo l'applicazione delle regole, il documento deve essere visualizzabile senza richiamare l'AI. Usa vincoli e misure relative appropriati ai diversi formati delle slide. Mantieni stili e palette senza far dipendere la composizione da template rigidi.

## 9. Chat AI e comandi condivisi

Tutta l'applicazione deve essere controllabile dalla chat. Utilizza Microsoft Agent Framework per orchestrare il dialogo, mantenendo gli strumenti applicativi indipendenti dal framework e dal provider.

L'agente deve conoscere slide corrente, selezione, sezione, pagina e configurazione di impaginazione. Esponi strumenti strutturati per leggere e cercare contenuti, creare e modificare slide e oggetti, cambiare descrizioni e note, applicare regole, gestire script e animazioni, impaginare ed esportare.

Editor, script e AI devono usare lo stesso sistema di comandi. L'AI non modifica direttamente strutture arbitrarie o file interni. Valida le operazioni, mostra subito il risultato e supporta annullamento. Le operazioni composte devono evitare stati parziali in caso di errore.

Verifica le risposte AI rispetto alla versione corrente del documento se nel frattempo sono intervenute modifiche. Mantieni separati cronologia della chat e contenuti persistenti. Credenziali e configurazioni dei servizi sono esterne al documento.

Esempi: «Crea una slide quadrata», «Genera dalla descrizione», «Sposta il titolo», «Dividi questa slide in tre», «Riformatta tutti i codici C#», «Disponi queste sei slide su A4», «Riduci gli spazi», «Esporta in PDF A5».

## 10. Descrizioni e note tramite dialog

La descrizione è contenuto di primo livello: l'utente può creare una slide vuota, descrivere ciò che vuole vedere e solo dopo generare la slide. Supporta anche il percorso inverso: descrivere una slide esistente.

La descrizione può includere contenuti, atmosfera e istruzioni compositive e non è necessariamente testo visibile sulla slide. Consenti generazione e aggiornamento espliciti dalla descrizione; non rigenerare automaticamente al cambio del testo, preservando il controllo sulle modifiche manuali.

Gestisci descrizione e note aggiuntive con formattazione di base in una dialog, con salva e annulla. Mostra un indicatore sulle slide che contengono tali informazioni. Non creare pannelli permanenti laterali o inferiori per le note. La chat può avere una propria area richiudibile.

Descrizioni e note non appaiono nella presentazione visuale né nel PDF standard.

## 11. Riordino e sezioni

Realizza una vista a miniature in griglia organizzata per sezioni. Supporta drag and drop, selezione e spostamento multipli, spostamento tra sezioni, duplicazione, eliminazione e doppio clic per aprire l'editor.

Consenti creazione, rinomina, riordino, espansione e compressione delle sezioni. Eliminando una sezione, permetti di mantenere le slide oppure eliminare anche il contenuto.

L'ordine corrisponde alla sequenza di presentazione e lettura. Una sezione non equivale automaticamente a una pagina o riga: il suo effetto sull'impaginazione è configurabile.

## 12. Presentazione su schermo

Mostra una slide alla volta senza strumenti di editing. Supporta avvio dalla prima slide o dalla corrente, avanti e indietro, tastiera, controlli essenziali, schermo intero quando disponibile ed Esc.

Mantieni le proporzioni delle slide. Configura lo spazio residuo con colore uniforme, incluso nero, o immagine di sfondo. Slide panoramiche, quadrate e verticali devono poter condividere lo stesso schermo senza deformazioni.

## 13. Vista pagina e tavole

Aggiungi una vista pagina che sia ambiente di modifica dell'impaginazione e anteprima del PDF. Supporta A3, A4, A5 e formati personalizzati, con orientamento orizzontale o verticale.

Controlla margini sui quattro lati, spaziature orizzontali e verticali, dimensioni individuali delle slide nella pagina, allineamenti, bordi e sfondo. Usa maniglie, campi numerici, slider e controlli visuali con anteprima immediata.

Consenti sia griglia regolare con numero di slide per pagina configurabile e celle uniformi, sia composizione a flusso con slide di proporzioni e dimensioni differenti, adatta anche alle tavole a fumetti.

## 14. Flusso e interruzioni

Nel flusso, le slide seguono l'ordine del documento e passano alla riga o pagina successiva quando lo spazio è esaurito. Supporta interruzioni esplicite di riga e di pagina prima di una slide.

Per ogni sezione consenti prosecuzione del flusso, nuova riga o nuova pagina. Le interruzioni non devono richiedere sezioni artificiali.

Ridimensionare una slide nella pagina aggiorna la disposizione delle successive. Segnala i contenuti che non rientrano nell'area utile. Non riordinare silenziosamente le slide per riempire i vuoti.

## 15. Bordi delle vignette

Supporta bordo assente o visibile, colore, spessore, stile ed eventuale arrotondamento degli angoli, con stili condivisi e modifiche locali.

Il bordo della slide nella pagina è distinto dai bordi dei suoi oggetti e non altera le coordinate interne.

## 16. Codice mostrato e codice eseguibile

Distingui codice visualizzato con evidenziazione sintattica e codice eseguibile. Ogni blocco dichiara il linguaggio e può contenere codice incorporato nell'XML o un riferimento a file associato.

Per il codice mostrato supporta tema, font, dimensione, numeri di riga opzionali, evidenziazione di righe o intervalli e gestione dell'eccedenza dello spazio.

Non tutto il codice mostrato è eseguibile. Consenti di collegare un esempio visualizzato a un'azione di esecuzione esplicita e di riportare risultati nel documento quando richiesto.

## 17. Scripting

Prevedi adapter per PySharp e C# scripting dietro un contratto comune. Non inventare API di PySharp: verifica il progetto quando disponibile.

Gli script possono operare su documento, sezione, slide, oggetto e riproduzione. Il contesto espone gli oggetti interessati, API grafiche, comandi e servizi consentiti.

Supporta creazione e modifica, formattazione, generazione grafica, animazioni ed esempi eseguibili. Le modifiche persistenti passano dai comandi comuni e sono annullabili.

Aprire un documento non deve eseguire automaticamente codice. Distingui animazioni dichiarative ed esecuzione general purpose. Quest'ultima richiede un ambiente separato e limiti appropriati: caricare un assembly separato non costituisce isolamento.

## 18. Animazioni e continuità tra slide

Salva nell'XML oggetti destinatari, proprietà animate, valori iniziali e finali o fotogrammi chiave, durata, ritardo, interpolazione, sequenze, parallelismo ed eventi di avvio.

Supporta inizialmente movimento, ridimensionamento, rotazione e opacità. Prevedi avvio all'ingresso nella slide, avanzamento dell'utente o comando/script esplicito.

Separa stato persistente e stato temporaneo di riproduzione: ripetere o fermare l'animazione non deve accumulare cambiamenti sulle coordinate originali.

Prevedi identificativi di continuità tra oggetti di slide successive per transizioni in cui gli oggetti cambiano posizione e dimensioni. Nel PDF consenti scelta dello stato statico rappresentativo: iniziale, finale o istante specifico.

## 19. Azure Speech

Integra speech to text con Azure AI Speech. Prepara dipendenze e servizi configurabili senza account, chiavi o endpoint inventati. L'account verrà fornito successivamente.

Supporta avvio/arresto microfono, stato di ascolto, trascrizione parziale e definitiva, correzione e invio alla chat. Per impostazione predefinita, il testo trascritto diventa una bozza modificabile prima dell'invio.

Condividi il contratto tra Server e Hybrid e adatta l'acquisizione audio. In Blazor Server il microfono appartiene al browser dell'utente. Mantieni le credenziali fuori dal client e dall'XML. La sintesi vocale non è richiesta in questa fase.

## 20. Importazione ed esportazione PPTX

Supporta import ed export PPTX come conversioni potenzialmente distruttive. È accettabile perdere caratteristiche non rappresentabili o non supportate. Non è richiesta conservazione completa attraverso esportazione e successiva importazione.

Mantieni modificabili gli elementi supportati dove possibile: dimensioni, ordine, testi formattati, immagini, forme, sfondi, note e sezioni secondo le capacità del convertitore. Non convertire sistematicamente ogni slide in una sola immagine.

Mostra un riepilogo delle caratteristiche perse, adattate o ignorate. L'import crea un nuovo documento nativo; l'export non modifica né sostituisce il documento aperto.

Per l'export in PPTX, che usa un formato comune delle slide, adatta proporzionalmente le slide native a una superficie di destinazione comune con lo sfondo scelto. Semantica, script, impaginazione e altre estensioni possono andare perse: il formato nativo resta quello completo.

Non richiedere PowerPoint installato. Valuta separatamente lettura/scrittura PPTX, rendering e PDF; esplicita limiti e licenze delle librerie, incluse dipendenze commerciali prima di adottarle.

## 21. Esportazione PDF

Esporta usando la stessa impaginazione mostrata nella vista pagina. Supporta A3, A4, A5 e personalizzato; orientamento; una slide per pagina; numero configurabile in griglia; flusso; margini, spaziature, bordi e sfondi.

Il PDF è statico e non conserva interattività, esecuzione del codice o animazioni come comportamenti. Usa lo stato visuale scelto per le animazioni. Escludi descrizioni e note dal PDF standard.

Non implementare stampa diretta. L'importazione PDF è rinviata a una fase successiva.

## 22. Interfaccia e coerenza

Le tre modalità principali sono editor della singola slide, riordino per sezioni e vista pagina. Privilegia lo spazio per il contenuto. Usa barre per operazioni frequenti e dialog per proprietà accessorie, note, formati e stili. Evita proliferazione di pannelli permanenti.

Una modifica al contenuto deve aggiornare tutte le viste. Una modifica alla dimensione sulla pagina deve influire sull'impaginazione, senza cambiare il contenuto interno. Una modifica al formato della pagina non cambia le proporzioni delle slide.

## 23. Ambito e sviluppo incrementale

Non sono richiesti in questa fase collaborazione simultanea, commenti e revisioni, grafici/SmartArt, oggetti incorporati, macro di PowerPoint, audio e video, stampa diretta o import PDF. Animazioni e scripting sono invece parte del progetto e sostituiscono la loro esclusione iniziale.

Prima del codice, presenta una proposta con struttura della soluzione, modello e XML, rendering, comandi, architettura Server/Hybrid, motore di impaginazione, adapter AI/Speech/script, librerie e licenze, limiti e piano di implementazione.

Prevedi fin dall'inizio XML, semantica, comandi condivisi, geometrie indipendenti e contratti di integrazione. Procedi per incrementi verificabili: documento ed editor; sezioni e descrizioni; presentazione; impaginazione e PDF; chat; scripting e animazioni; conversioni PPTX e input vocale secondo le dipendenze concrete.

Distingui sempre funzionalità implementate e pianificate. Chat, script e animazioni devono operare sul modello reale dell'applicazione, evitando sistemi paralleli che generino risultati non modificabili.
