# Smile

*English summary: Smile is a single-player adventure / survival game made in Unity 6 (HDRP). Alex, a survivalist cut off by a mountain storm, ends up in a valley full of lost robots that are searching for their missing maker, a mad scientist. This repository holds the game's own code, shaders, robot voices and design documents. Third-party Asset Store content is not included, so the project does not open as a complete game from this repository alone.*

---

## O grze

**Smile** to przygodowa gra survivalowa z widokiem z trzeciej osoby, robiona w Unity 6 z renderowaniem HDRP.

Alex, survivalowiec na wyprawie w góry, zostaje odcięty przez burzę: lawina kamieni zasypuje drogę powrotną w dolinie. W górach znajduje robota przygniecionego skałami i go uwalnia. Robot opowiada, że jego twórca, szalony naukowiec, zaginął rok temu, a wszystkie jego roboty wyruszyły go szukać. Robot prowadzi Alexa w dół górską drogą do Bubby na stacji benzynowej, pierwszego człowieka w tej dolinie. Stąd zaczyna się przygoda: przetrwanie, zadania od ludzi, 42 roboty z własnym życiem i tajemnica Adama, robota leżącego na stole w podziemnym laboratorium.

Styl: realistyczny świat z neonowymi akcentami, „złota godzina”, dużo humoru w tekstach i głosach robotów.

## Silnik i technologia

| | |
|---|---|
| Silnik | Unity 6 (6000.6), High Definition Render Pipeline |
| Sterowanie | nowy Input System |
| Język | C# (asynchronicznie przez `Awaitable`) |
| Mapa | 4 x 4 km, teren generowany i dopracowywany skryptami edytora |
| Głosy robotów | wygenerowane skryptem (Kokoro TTS + lekki „robotyczny” filtr) |

## Systemy gry

Każdy system ma własny folder `Assets/Smile<Nazwa>/` i własną przestrzeń nazw w C#.

| Folder | Co robi |
|---|---|
| `SmileCharacter` | Alex: chodzenie, bieganie, wspinaczka, kamera, animacje, zbieranie i podnoszenie rzeczy, koło emotek |
| `SmileSurvival` | przetrwanie w stylu SCUM: ekwipunek, crafting, głód, pragnienie, temperatura, zegar dnia, zapis gry, interfejs |
| `SmileMind` | **umysły robotów**: potrzeby, przyjaźnie i kłótnie, podróże po całej mapie, spotkania przy ognisku, prawdziwe głosy, ekrany z oczami (szczegóły: [docs/SmileMind.md](docs/SmileMind.md)) |
| `SmileFarm` | cyberfarma szalonego naukowca: dom, hangar, laboratorium z windą, ciało robotów (`SFLostRobot`), roboty-mieszkańcy farmy |
| `SmileMap` | budowanie mapy: teren, rzeki, kanał, drogi, skały, jaskinia, przydrożny bar, kuźnia, doliny |
| `SmileQuest` | zadania, dziennik zadań, mapa zadań, łowiska |
| `SmileStory` | postacie fabularne (Bubba, Winston, handlarz i inni) i ustawienie Rozdziału 1 |
| `SmileWildlife` | zwierzęta, ich pojawianie się na mapie, walka wręcz |
| `SmileWater` | powierzchnia wody, wodospady, piana przy brzegu, widok pod wodą |
| `SmileWeather` | deszcz, mokre powierzchnie, burza |
| `SmileWind` | wiatr w liściach, trawie i korze drzew |
| `SmileShader` | wspólny „styl Smile”: wyostrzenie, głębokie cienie, neon |
| `SmileDiagnostics` | narzędzie F3/F4 do mierzenia wydajności w trakcie gry |

## Stan projektu (grudzień 2026)

**Zrobione i gotowe do pokazania:** niebo i mgła złotej godziny, rzeka i kanał, cyberfarma z hangarem, laboratorium i windą, chodzący mech z kabiną, przydrożny bar z parkingiem, jaskinia z podziemnym laboratorium i drzwiami na kod, 42 roboty z własnym życiem towarzyskim, dzikie zwierzęta i ścinanie drzew, ruch i wspinaczka Alexa, ekwipunek, crafting, zapis gry, menu opcji, pierwszy system zadań.

**Jeszcze nie zrobione:** historia naprawy Adama, bossowie, zbroje i ubrania w kilku poziomach, łódź podwodna i podwodne jaskinie, scenka otwierająca i zakończenie, prawdziwa noc (zegar gry stoi na razie w południe).

## Plan projektu

Kolejność, w jakiej gra ma rosnąć. Każdy etap ma być grywalny sam w sobie.

1. **Zwiastun („vertical slice”)**: prolog z burzą i lawiną, uwolnienie robota spod skał, Bubba na stacji benzynowej, krótka zapowiedź Adama na końcu. Do tego prawdziwy wieczór i noc do nagrań, narzędzie do kamer i nagrywania, jedna walka ze „złym robotem”, krótka scena pod wodą, muzyka i dźwięk.
2. **Szkielet zadań**: zadania od ludzi, minimapa i strzałki zadań, rozmowy ze zleceniodawcami.
3. **Adam chodzi**: pierwsza pełna pętla fabularna, czyli zebranie części i naprawa Adama.
4. **Ubrania**: odzież i jej poziomy (ciepło, ochrona, kieszenie).
5. **Złe roboty i zbroja**: wrogie roboty, walka, zbroje w kilku poziomach.
6. **Jezioro i łódź podwodna**: naprawa małej łodzi, podwodne jaskinie.
7. **Trzech bossów**.
8. **Scenka otwierająca i zakończenie**.

Równolegle rozwija się przetrwanie (ścinanie drzew, kamienie, ognisko, namiot, łowienie ryb, pułapki) i umysły robotów (plan w [docs/SmileMind.md](docs/SmileMind.md#plan-rozbudowy)).

### Postacie (propozycja, do potwierdzenia)

| Postać | Rola |
|---|---|
| Winston | szalony naukowiec, który zaginął |
| Bubba | mechanik w przydrożnym barze, pierwszy zleceniodawca |
| Handlarz (Old Scrap) | wymienia części i sekrety |
| Bandyci | wroga banda |
| Pustelnik | mroczny myśliwy z lasu, zadania łowieckie |
| Właściciel baru, grotołaz, leśniczy, mieszkańcy miasteczka | zadania poboczne |

## Co jest w tym repozytorium, a czego nie ma

**Jest:** cały własny kod gry (C#), własne shadery, głosy robotów i ich dźwięki, narzędzie do generowania głosów oraz dokumenty projektowe. Lista: [docs/ZAWARTOSC.md](docs/ZAWARTOSC.md).

**Nie ma:**
- paczek z Unity Asset Store i innych modeli, tekstur, animacji i dźwięków od innych autorów (ich licencje nie pozwalają ich udostępniać),
- scen, terenu, prefabów i materiałów (opierają się na tych paczkach i ważą kilka GB),
- trzech shaderów wygenerowanych z kodu HDRP (`Smile/Surface`, `Smile/Surface Layered`, `Smile/Character`), bo powstają z kodu Unity na innej licencji,
- folderu `Library`, kopii zapasowych, logów i ustawień lokalnych.

Dlatego tego repozytorium nie da się otworzyć jako kompletnej gry. Kod pokazuje, jak gra działa, i można go czytać, przeglądać i omawiać.

## Narzędzia

- `Tools/SmileMindVoice/make_voices.py`: czyta wszystkie zdania robotów z `MindVoice.cs` i nagrywa je czterema głosami. Instrukcja w `Tools/SmileMindVoice/README.txt`.

## Prawa

Kod i dokumenty: © autor gry Smile, wszelkie prawa zastrzeżone, dopóki w repozytorium nie pojawi się plik `LICENSE`. Dźwięki z folderu `SmileMindVoice` pochodzą od Kenney (CC0, plik licencji leży obok nich).
