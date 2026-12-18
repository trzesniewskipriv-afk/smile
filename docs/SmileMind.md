# SmileMind: umysły robotów

*English summary: SmileMind gives the 42 lost robots of Smile a mind of their own, fully offline. Each robot has six needs, a personality, friendships and rivalries with the other robots, a calendar with campfire meetings every three days, long journeys across the 4 km map without a NavMesh, a job with a human for the helpful ones, real spoken voices and animated eye screens. The cost is about 0.1 to 0.3 ms per frame for all robots together, with no allocations while the game runs.*

---

## Spis treści

1. [Po co jest SmileMind](#po-co-jest-smilemind)
2. [Roboty](#roboty)
3. [Trzy warstwy mózgu](#trzy-warstwy-mózgu)
4. [Potrzeby i charakter](#potrzeby-i-charakter)
5. [Co robot może zrobić](#co-robot-może-zrobić)
6. [Przyjaciele i rywale](#przyjaciele-i-rywale)
7. [Kalendarz i spotkania przy ognisku](#kalendarz-i-spotkania-przy-ognisku)
8. [Podróże po całej mapie](#podróże-po-całej-mapie)
9. [Praca dla ludzi](#praca-dla-ludzi)
10. [Mowa i głosy](#mowa-i-głosy)
11. [Ekrany z oczami](#ekrany-z-oczami)
12. [Narzędzia w edytorze](#narzędzia-w-edytorze)
13. [Wydajność](#wydajność)
14. [Pliki](#pliki)
15. [Plan rozbudowy](#plan-rozbudowy)

---

## Po co jest SmileMind

Szalony naukowiec zaginął rok temu i jego roboty rozeszły się po dolinie, żeby go szukać. Gracz ma czuć, że te roboty **żyją same z siebie**, także wtedy, gdy Alex na nie nie patrzy: mają swoje sprawy, humory, przyjaciół i wrogów, wędrują po całej mapie, a co kilka dni spotykają się wieczorem przy ognisku. Pamiętają, jak Alex je traktuje, i mówią mu to prosto w oczy, często z humorem:

> „Unit 17 remembers the battery. Unit 17 has updated your trust score to 63%.”
>
> „Unit 9 has not forgiven the kick. Unit 9 has two gigabytes of grudges.”

Wszystko działa **bez internetu i bez modelu językowego**. Dodatkowy „mózg” oparty na Claude może kiedyś dojść jako warstwa opcjonalna (zobacz plan rozbudowy).

## Roboty

- **42 roboty**: 40 wędrowców i dwóch mieszkańców farmy (Unit 41 i Unit 42), którzy zostają w domu.
- **Ciało** to komponent `SFLostRobot` z systemu SmileFarm. Chodzi po terenie bez NavMesh: sam próbkuje wysokość terenu, omija wodę i strome zbocza, sprawdza przeszkody przed sobą. Bez umysłu robot po prostu kręci się losowo po okolicy.
- **Umysł** to komponent `MindRobot`, który siedzi obok ciała i nim steruje: mówi mu, dokąd iść, jak szybko i w jakiej pozie (rozgląda się, stoi, patrzy na kogoś, macha, kuli się ze strachu, wyłącza się).

## Trzy warstwy mózgu

1. **Odruchy (co klatkę):** chodzenie i omijanie przeszkód (ciało), plus zmysły: stożek widzenia z testem linii wzroku, słuch (kroki Alexa: sprint słychać z 20 m, bieg z 11 m, chód z 6 m, skradanie z 2 m), drapieżniki w pobliżu, ogniska.
2. **Potrzeby (co 0,5 s, po kolei):** robot aktualizuje swoje sześć potrzeb, ocenia punktami każdą możliwą czynność i wybiera najlepszą („utility AI”). Żeby nie skakał z zadania na zadanie, obecna czynność dostaje mały bonus i trzyma się jej co najmniej 3 s. Ucieczka przed drapieżnikiem przerywa wszystko.
3. **Życie towarzyskie (gdy coś się dzieje):** rozmowy, przyjaźnie, kłótnie, spotkania, podróże, praca.

Roboty myślą **na zmianę**: `MindDirector` daje w każdej klatce myśl tylko jednemu lub dwóm robotom, tak żeby każdy pomyślał raz na pół sekundy. To ok. 84 myśli na sekundę dla 42 robotów i zero zacięć.

## Potrzeby i charakter

**Sześć potrzeb** (każda od 0 do 1):

| Potrzeba | Rośnie, gdy… | Spada, gdy… |
|---|---|---|
| Bateria | (spada) przy chodzeniu, wolniej w spoczynku | robot opala się w słońcu, siedzi przy ognisku albo ładowarce |
| Rdza | mija czas, szybciej nocą i przy wodzie | robot suszy się przy ogniu albo w schronieniu; mocno zardzewiały chodzi wolniej |
| Strach | widzi drapieżnika, jest noc | mija czas, jest w towarzystwie |
| Ciekawość | mija czas | coś ogląda, wędruje, obserwuje Alexa |
| Samotność | jest sam | ma towarzystwo, rozmawia |
| Zaufanie do Alexa | Alex jest blisko i miły, wita się, rozmawia | Alex go męczy (za dużo zaczepek pod rząd) |

Gdy bateria spadnie do zera, robot **wyłącza się** (drony lądują) i stoi, dopóki słońce go nie podładuje. Wtedy włącza się z dźwiękiem restartu.

**Charakter** to cztery stałe cechy (odwaga, towarzyskość, ciekawość, lojalność) i jeden z sześciu typów:

| Typ | Jaki jest |
|---|---|
| Nervous (Nerwus) | szybko się boi, gada szybko i dużo |
| Chatty (Gaduła) | uwielbia towarzystwo i plotki |
| Explorer (Odkrywca) | ciągnie go w świat, daleko podróżuje |
| Loyal (Lojalny) | szybko ufa Alexowi, chętnie za nim chodzi i pomaga |
| Grumpy (Zrzęda) | burczy, łatwo się obraża |
| Dreamer (Marzyciel) | gapi się w słońce i w gwiazdy |

Charakter każdego robota jest losowany z „ziarna” zależnego od numeru, więc Unit 8 ma zawsze ten sam charakter.

## Co robot może zrobić

| Czynność | Opis |
|---|---|
| Wander | kręci się po okolicy |
| Recharge | ładuje baterię: w dzień opala się (wszystkie opalające się roboty patrzą w stronę słońca), w nocy przy ogniu lub ładowarce |
| Shelter | idzie do schronienia, żeby wyschnąć i schować się przed ciemnością |
| Campfire | siada w kręgu przy ognisku w nocy (miejsca w kręgu rozłożone „złotym kątem”, żeby nikt nie siedział na nikim) |
| FollowAlex | idzie za Alexem (wymaga zaufania) |
| Greet | podbiega do Alexa i macha |
| Flee | ucieka przed drapieżnikiem |
| VisitFriend | idzie do innego robota pogadać; odwiedzany odwraca się w jego stronę |
| WatchAlex | trzyma grzeczny (albo podejrzliwy) dystans i się gapi |
| Job | robot-pomocnik pracuje dla człowieka |
| Travel | podróż przez całą mapę: do starego przyjaciela, w znane miejsce albo po prostu gdzieś daleko |
| Gather | co kilka dni idzie na spotkanie przy ognisku |
| Avoid | rywal jest blisko, więc robot obrażony odchodzi |
| PowerDown | bateria pusta (nie jest wybierana, tylko wymuszana) |

## Przyjaciele i rywale

Każda para robotów ma jedną **więź** od -100 (zaprzysięgli wrogowie) do +100 (najlepsi przyjaciele). Na starcie wszyscy są sobie obcy (0), poza kilkoma starymi przyjaźniami i urazami z czasów na farmie.

| Więź | Relacja |
|---|---|
| od 75 | najlepsi przyjaciele |
| od 40 | przyjaciele |
| od 11 | życzliwi |
| około 0 | obcy |
| poniżej -10 | chłodni |
| od -40 w dół | rywale |

Więź zmienia się przy rozmowie (w odwiedzinach albo przy ognisku):

- **obcy** zbliżają się do przyjaźni albo do wrogości, zależnie od tego, jak pasują do siebie ich charaktery i w jakim są humorze,
- **przyjaciołom** powoli rośnie napięcie, aż pewnego złego dnia kończy się kłótnią i stają się rywalami,
- **rywale** unikają się i wymieniają złośliwości, ale **urazy z czasem bledną** (domyślnie o 4 punkty na godzinę gry). Gdy emocje opadną, jedna dobra rozmowa (najłatwiej przy ognisku) wystarcza, żeby się pogodzić.

Wszystko mieści się w trzech małych tablicach dla wszystkich par (ok. 12 KB).

## Kalendarz i spotkania przy ognisku

Zegar gry stoi na razie w południe, więc roboty mają **własny kalendarz**: biegnie 20 razy szybciej niż w rzeczywistości (1 dzień gry = 72 minuty), a gdy zegar gry ruszy, kalendarz będzie po prostu za nim podążał.

**Co 3 dni** (dzień 1, 4, 7…) roboty z każdej części mapy idą wieczorem do najbliższego **ogniska spotkań**. Na mapie jest 9 takich miejsc (siatka 3 x 3 na całej mapie) plus ognisko na farmie. Każde to krąg kamieni i pni, a ogień, światło, trzask i ciepło pojawiają się tylko w czasie spotkania. Najdalsze roboty wyruszają pierwsze, potem wszyscy siadają w kręgu i po kolei mówią. Przy ognisku zaczyna się najwięcej przyjaźni, tu godzą się starzy wrogowie i tu opowiada się historie.

## Podróże po całej mapie

Roboty nie mają NavMesh, a mimo to potrafią przejść przez całą mapę 4 x 4 km:

- **Atlas (`MindAtlas`)**: mapa świata pocięta na 256 x 256 kwadratów po 16 m. Każdy kwadrat wie, czy jest suchym lądem i czy nie jest za stromy. Robot, który chce iść daleko, dostaje trasę (algorytm A*) jako kilka punktów, a resztę (drzewa, skały, domy) omija sam. Atlas uczy się mapy w pierwszych sekundach gry, po kawałku w każdej klatce. Zajmuje ok. 2 MB wspólne dla wszystkich robotów.
- **Objazd (`MindDetour`)**: gdy robot idzie, ale nie zbliża się do celu (ściana hangaru, płot, zaparkowany samochód), dokładniejszy planer sprawdza 80 m wokół niego w kwadratach po 1,25 m i podaje kilka narożników: „przez drzwi, za róg i dalej”. Obsługuje jednego robota naraz, ok. 1 ms na klatkę.
- Robot, który utknie, zaznacza kwadrat przed sobą jako zablokowany, więc następna trasa go omija.
- Cele podróży: dawni przyjaciele, ogniska spotkań i znane miejsca (farma, bar, stacja benzynowa, fabryka, miasteczko, obóz handlarza, jezioro, jaskinia). Robot zapowiada, dokąd idzie: „I'm off to the diner.”

## Praca dla ludzi

Od 2. dnia roboty pomocnicze, które mają dość zaufania (60%), szukają pracy u ludzi (`MindHuman`). Biorą wolne miejsce przy człowieku, przeszukują okolicę, przynoszą znalezione rzeczy i odpoczywają między zmianami. Każda dostawa jest liczona i ogłaszana zdarzeniem, więc system zadań może za nią kiedyś płacić (złom, drewno, plotka). Pomocnik, który ufa Alexowi, czasem ma dla niego mały prezent.

Na razie ludzie to **pięć prostych kapsuł** (kucharz, mechanik, brygadzista, osadnik, rybak). Później zastąpią je prawdziwe postacie fabularne, a komponent zostanie.

## Mowa i głosy

- **Rozmowa z Alexem**: Alex podchodzi do robota (do 4,5 m) i wciska **Q**. Robot staje, odwraca się i odpowiada zdaniem dobranym do swojego charakteru, potrzeb, zaufania, tego, co robi, i tego, co się ostatnio działo w jego życiu towarzyskim. Rozmowa zmniejsza samotność i dodaje trochę zaufania. Czwarta zaczepka w ciągu 6 sekund to już męczenie robota i zaufanie spada.
- **Okrzyki**: robot w pobliżu Alexa mówi, co robi („Wolf! Nope!”).
- **Rozmowy robotów**: dwa roboty, które się spotkają albo siedzą przy ognisku, mówią do siebie po kolei. Przyjaciele są mili, rywale się docinają, czasem się godzą.
- **Prawdziwe głosy, bez dymków**: każde zdanie słychać z głośnika na samym robocie, więc Alex wie, kto mówi i skąd. Na ekranie jest tylko mały napis „[Q] Talk” i opcjonalnie jedna linia napisów na dole.
- **312 zdań x 4 głosy**, wygenerowane skryptem `Tools/SmileMindVoice/make_voices.py` (silnik Kokoro, lekki „blaszany” filtr). Zdania z liczbami („Unit 17 needs a break”) są sklejane z kawałków: „Unit” + „17” + „needs a break”. Każdy robot ma jeden z czterech głosów na własnej wysokości, więc 42 roboty nie brzmią jak 4. Zdanie bez nagrania robot „wypiszcza”.
- **Dźwięki**: westchnienie przy wyłączaniu, melodyjka restartu, pisk paniki, piknięcia (Kenney, CC0).
- Słychać tylko roboty w pobliżu Alexa. Reszta mapy milczy i nic nie kosztuje.

## Ekrany z oczami

Każdy robot ma **animowane oczy** na czarnym ekranie: mrugają, rozglądają się, patrzą na Alexa, podskakują przy mówieniu i zmieniają kształt z humorem robota (^^ szczęście, serduszka, złe skosy, senne szparki, małe drżące oczka ze strachu, migotanie przy słabej baterii, gaśnięcie przy pustej). Roboty, które mają już twarz, dostają ekran na piersi. Miejsce na ekran jest mierzone raz dla każdego modelu w edytorze, a ekran jest przyczepiony do kości pod spodem, więc porusza się razem z animacją.

## Narzędzia w edytorze

Menu **Tools > Smile Mind**:

| Polecenie | Co robi |
|---|---|
| 1. Give minds to all robots | dodaje umysł każdemu robotowi w scenie (przez API Unity, z możliwością cofnięcia), tworzy plik ustawień i miejsca przy farmie |
| 2. Remove all minds | usuwa umysły |
| 3. Build the social world | stawia ogniska spotkań, znane miejsca i ludzi-kapsuły pod jednym obiektem „SmileMind World” |
| Monitor | podgląd głowy każdego robota na żywo: czynność, potrzeby, czy widzi lub słyszy Alexa, myśl, punkty każdej czynności, przyjaciele i rywale, podróż, praca. Przyciski testowe: +1 h / +6 h, „Meet now”, „Force night” |
| Eye screens | mierzenie miejsc na ekrany, sprawdzanie, czy ekran nie chowa się w ciele, zdjęcia robotów |

Wszystkie liczby do strojenia są w jednym pliku: `Resources/SmileMindSettings.asset` (myślenie, zmysły, bateria, rdza, uczucia, powitania, podróże, przyjaciele i rywale, ognisko, pomaganie ludziom, mowa, ekrany).

## Wydajność

- ok. **0,1 do 0,3 ms na klatkę** dla wszystkich robotów razem,
- **zero alokacji pamięci w trakcie gry** (bez skoków od odśmiecania pamięci),
- dalekie roboty aktualizują oczy i ruch rzadziej, a mowę słychać tylko w pobliżu Alexa,
- pliki dźwiękowe zostają skompresowane w pamięci (kilka MB zamiast setek).

## Pliki

| Plik | Rola |
|---|---|
| `Runtime/MindRobot.cs` | umysł jednego robota: zmysły, potrzeby, decyzje, sterowanie ciałem |
| `Runtime/MindDirector.cs` | daje robotom myśleć po kolei, prowadzi wspólne rzeczy |
| `Runtime/MindWorld.cs` | wspólny obraz świata: gdzie jest Alex, ile hałasuje, pora dnia, słońce, kalendarz robotów |
| `Runtime/MindTypes.cs` | czynności, typy charakteru, potrzeby, cechy |
| `Runtime/MindSettings.cs` | wszystkie liczby do strojenia |
| `Runtime/MindSocial.cs` | więzi, napięcia, urazy, przebieg rozmów |
| `Runtime/MindGathering.cs` | rozkład spotkań przy ognisku |
| `Runtime/MindAtlas.cs` | mapa świata i trasy A* |
| `Runtime/MindDetour.cs` | dokładne objazdy przeszkód |
| `Runtime/MindSpot.cs` | znane miejsca: schronienia, ładowarki, ogniska, punkty orientacyjne |
| `Runtime/MindHuman.cs` | człowiek, dla którego pracują pomocnicy |
| `Runtime/MindVoice.cs` | wszystkie zdania robotów |
| `Runtime/MindSpeech.cs` | odtwarzanie nagranych głosów i sklejanie zdań z liczbami |
| `Runtime/MindTalk.cs` | rozmowy, okrzyki, klawisz Q, prezenty, napisy |
| `Runtime/MindVoiceSounds.cs` | dźwięki robotów |
| `Runtime/MindMoods.cs` | humor pokazywany na ekranie |
| `Runtime/MindEyes.cs`, `MindPlacement.cs`, `MindEyeMounts.cs` | ekrany z oczami i ich umiejscowienie |
| `Runtime/MindGrounding.cs` | stawia stopy robotów na ziemi |
| `Editor/*` | menu, monitor, budowanie świata, narzędzia ekranów, import głosów |

---

## Plan rozbudowy

Kolejność proponowana. Każdy krok ma działać sam, bez czekania na następne.

### 1. Zapisywanie stanu robotów
**Co:** przyjaźnie, urazy, kalendarz, potrzeby i miejsce każdego robota trafiają do zapisu gry.
**Dlaczego:** dziś po wczytaniu gry wszystkie roboty zaczynają od nowa.
**Jak:** funkcje zapisu i odczytu (`MindSocial.Write/Read`, `MindRobot.Capture/Restore`) już są; trzeba je podłączyć do systemu zapisu SmileSurvival jako dodatkowy „dostawca” danych.

### 2. Pamięć i plotki
**Co:** roboty pamiętają konkretne zdarzenia („Alex dał mi baterię”, „Alex mnie kopnął”, „wilk przy jeziorze”), każde z emocją i ważnością. Mało ważne wspomnienia z czasem znikają. Przy spotkaniu roboty wymieniają się wspomnieniami jako plotkami, które przy każdym powtórzeniu trochę się zmieniają.
**Efekt:** reputacja Alexa rozchodzi się po mapie. Robot, którego Alex nigdy nie spotkał, może już o nim „słyszeć” i witać go ciepło albo podejrzliwie.
**Nowe zdania:** „Unit 12 told me you share batteries. Unit 12 also told me the moon is a charger.”

### 3. Uderzenie robota ma konsekwencje
**Co:** roboty mogą dostać obrażenia. Uderzenie zostaje w pamięci, przy zerze zdrowia robot się wyłącza, a potem restartuje się z urazą.
**Efekt:** gracz czuje, że jego zachowanie się liczy; przyda się też przy „złych robotach” z fabuły.

### 4. Nauka przez patrzenie
**Co:** robot-naśladowca, który widzi, jak Alex coś zbiera, uczy się tej pracy. Chodzi tylko do odnawiających się miejsc (krzaki, drewno, kamienie, nigdy skrzynie), zbiera i zanosi Alexowi, jeśli mu ufa.

### 5. Prawdziwi ludzie zamiast kapsuł
**Co:** kapsuły kucharza, mechanika, brygadzisty, osadnika i rybaka zastępują postacie z fabuły (Bubba, handlarz, mieszkańcy). Dostawy robotów zaczynają się liczyć w zadaniach SmileQuest (nagrody: złom, drewno, plotki, wskazówki o naukowcu).

### 6. Roboty w fabule
- **Robot z prologu**: przygnieciony skałami, uwolniony przez Alexa, prowadzi go do Bubby. Ma pełny umysł i pamięta, że Alex go uratował.
- **Szukanie naukowca**: wieczorami część robotów chodzi z lampami po mapie i przy ognisku wymienia się „tropami”. Gracz może z tych rozmów wyłowić wskazówki.
- **Złe roboty**: osobna grupa z urazą do ludzi, która chroni swoje terytorium.
- **Reakcje na emotki**: taniec „ROBOT” z koła emotek schlebia jednym robotom, a innych wprawia w zakłopotanie.

### 7. Archiwum umysłu Adama
**Co:** robot, któremu Alex pomógł, może wgrać swoje wspomnienia do Adama. Charakter, lęki i żarty Adama składają się z tych wspomnień, więc każdy gracz dostaje trochę innego Adama. Gdy Adam śpi na stole w laboratorium, mamrocze urywki tych wspomnień.

### 8. Prawdziwa noc
**Co:** gdy zegar gry ruszy, kalendarz robotów przejdzie na zegar gry, a noc, schronienia, ogniska i świecące oczy zaczną działać w normalnej grze, a nie tylko w trybie testowym.

### 9. (Opcjonalnie) mózg Chatgpt
**Co:** dodatkowa warstwa, w której model językowy dobiera słowa i decyzje. Gra wybiera czynność tylko ze stałej listy i ją sprawdza. Klucz API nigdy nie trafia do gry (potrzebny jest własny serwer). Mózg offline zostaje zawsze jako zapas, więc gra działa bez internetu.

### Zasady na całą rozbudowę
- pamięć ma zostać mała (komputer, na którym powstaje gra, szybko ją wyczerpuje), bez alokacji w trakcie gry,
- każda nowa funkcja ma swoje liczby w `SmileMindSettings` i swój podgląd w monitorze,
- po każdej zmianie zdań trzeba ponownie wygenerować głosy,
- humor jest mile widziany, ale roboty śmieją się z siebie i z naukowca, nie z gracza.
