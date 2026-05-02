# Preferred tool pipelines — logiczne scenariusze użycia

Zasada ogólna: preferuj structured tools i stabilne identyfikatory (`handle`, `selector`, `sessionId`, `pid`) przed `SendKeys`, JavaScript i klikaniem po współrzędnych. Każdy GUI/web pipeline powinien kończyć się skanem, PageState, snapshotem albo screenshotem.

## 1. Desktop GUI: uruchomienie i skan nowej aplikacji
Pipeline: `StartProcess -> ScanApplicationUnderTest -> InspectWindowTree`
Użycie: uruchom AUT tylko raz, zbierz główne okno, child controls i pełniejsze drzewo okna.

## 2. Desktop GUI: reuse istniejącej instancji
Pipeline: `ListTrackedProcesses -> ScanApplicationUnderTest`
Użycie: sprawdź procesy śledzone i zeskanuj istniejące okno zamiast startować drugą instancję.

## 3. Desktop GUI: kliknięcie przycisku po handle
Pipeline: `ScanApplicationUnderTest -> ClickApplicationElement -> WaitForApplicationState`
Użycie: znajdź widoczny enabled BUTTON i kliknij go po handle, potem czekaj na modal lub zmianę tytułu.

## 4. Desktop GUI: kliknięcie z weryfikacją screenshotu
Pipeline: `ScanApplicationUnderTest -> ClickApplicationElement -> GetDesktopStateSnapshot`
Użycie: po kliknięciu zbierz snapshot pulpitu, żeby potwierdzić, czy pojawił się dialog lub error.

## 5. Desktop GUI: Browse for Folder pierwszy folder
Pipeline: `ScanApplicationUnderTest -> ClickApplicationElement -> WaitForApplicationState -> SelectFolderInDialog`
Użycie: kliknij akcję otwierającą dialog i ustaw oczekiwany folder przez structured dialog tool.

## 6. Desktop GUI: dwa kolejne folder dialogi
Pipeline: `ClickApplicationElement -> SelectFolderInDialog -> WaitForApplicationState -> SelectFolderInDialog`
Użycie: obsłuż pierwszy dialog, poczekaj na drugi i wybierz drugi folder bez restartowania AUT.

## 7. Desktop GUI: pole tekstowe po handle
Pipeline: `ScanApplicationUnderTest -> GetApplicationElementDetails -> SetApplicationElementText`
Użycie: znajdź edit control, potwierdź szczegóły i ustaw tekst bez SendKeys.

## 8. Desktop GUI: ComboBox/ListBox
Pipeline: `ScanApplicationUnderTest -> GetApplicationElementDetails -> SelectApplicationElementItem`
Użycie: wybierz pozycję z listy po tekście lub indeksie po wcześniejszej identyfikacji elementu.

## 9. Desktop GUI: element problematyczny
Pipeline: `ScanApplicationUnderTest -> GetElementInteractionPlan -> ClickApplicationElement`
Użycie: dla niestandardowej kontrolki pobierz plan interakcji, potem wybierz rekomendowaną akcję.

## 10. Desktop GUI: hover przed kliknięciem
Pipeline: `ScanApplicationUnderTest -> MoveMouseToApplicationElement -> HitTestApplicationUnderTest -> ClickApplicationElement`
Użycie: najedź na element zależny od hover, sprawdź hit-test i kliknij potwierdzony element.

## 11. Desktop GUI: fallback współrzędnych w obrębie elementu
Pipeline: `ScanApplicationUnderTest -> MoveMouseToApplicationElement -> HitTestApplicationUnderTest`
Użycie: gdy tekst/handle jest niejednoznaczny, ustaw kursor w elemencie i odczytaj co leży pod kursorem.

## 12. Desktop GUI: aktywny focus
Pipeline: `ClickApplicationElement -> GetFocusedApplicationElement -> SendKeysToApplicationUnderTest`
Użycie: kliknij pole lub okno, potwierdź focus i dopiero wtedy wyślij klawisze.

## 13. Desktop GUI: menu/dialog po skrócie
Pipeline: `ScanApplicationUnderTest -> SendKeysToApplicationUnderTest -> GetDesktopStateSnapshot`
Użycie: użyj klawiszy tylko jako świadomego fallbacku i potwierdź stan pulpitu.

## 14. Desktop GUI: modal error po akcji
Pipeline: `ClickApplicationElement -> WaitForApplicationState -> GetDesktopStateSnapshot -> InspectWindowTree`
Użycie: po kliknięciu czekaj, a jeżeli pojawi się błąd/modal, pobierz snapshot i drzewo.

## 15. Desktop GUI: diagnostyka zapętlenia
Pipeline: `GetDesktopStateSnapshot -> InspectWindowTree -> GetFocusedApplicationElement`
Użycie: zbierz stan pulpitu, drzewo i focus, aby stwierdzić, gdzie agent utknął.

## 16. Desktop GUI: zamknięcie procesu testowego
Pipeline: `ListTrackedProcesses -> StopProcess`
Użycie: po teście zatrzymaj procesy uruchomione i śledzone przez framework.

## 17. Desktop GUI: aplikacja już uruchomiona ręcznie
Pipeline: `ScanApplicationUnderTest -> GetDesktopStateSnapshot`
Użycie: zeskanuj proces po filePath/processName bez StartProcess, jeśli użytkownik uruchomił aplikację wcześniej.

## 18. Desktop GUI: kontrolka bez tytułu
Pipeline: `ScanApplicationUnderTest -> InspectWindowTree -> GetApplicationElementDetails`
Użycie: dla pustych Title zbierz drzewo i szczegóły elementów podrzędnych, zanim zdecydujesz o kliknięciu.

## 19. Desktop GUI: potwierdzenie tej samej instancji
Pipeline: `StartProcess -> ScanApplicationUnderTest -> ScanApplicationUnderTest`
Użycie: po starcie i po akcji skanuj ten sam PID, aby nie pracować na drugiej instancji.

## 20. Desktop GUI: wybór checkboxa
Pipeline: `ScanApplicationUnderTest -> GetApplicationElementDetails -> ClickApplicationElement -> ScanApplicationUnderTest`
Użycie: zidentyfikuj checkbox i kliknij, potem sprawdź stan po rescanie.

## 21. Web: otwarcie strony i analiza
Pipeline: `OpenBrowserSession -> GetBrowserPageState -> BrowserAnalyzeDom`
Użycie: otwórz URL i zbierz PageState oraz listę istotnych formularzy/linków/przycisków.

## 22. Web: login standardowy
Pipeline: `OpenBrowserSession -> BrowserFindElements -> BrowserLogin -> BrowserWaitForPageState`
Użycie: znajdź formularz logowania, wykonaj login i czekaj na stronę po zalogowaniu.

## 23. Web: login niestandardowy
Pipeline: `OpenBrowserSession -> BrowserFindElements -> BrowserSetElementValue -> BrowserSetElementValue -> BrowserClickElement`
Użycie: dla niestandardowego formularza wpisz login i hasło selektorami, potem kliknij submit.

## 24. Web: kliknięcie przycisku po tekście
Pipeline: `BrowserFindElements -> BrowserClickElement -> BrowserWaitForPageState`
Użycie: znajdź przycisk po tekście/selektorze i kliknij go, czekając na zmianę stanu.

## 25. Web: wybór select option
Pipeline: `BrowserFindElements -> BrowserReadElement -> BrowserSelectOption -> GetBrowserPageState`
Użycie: znajdź select, potwierdź opcje i wybierz właściwą pozycję.

## 26. Web: formularz wyszukiwania
Pipeline: `BrowserFindElements -> BrowserSetElementValue -> BrowserSendKeys -> BrowserWaitForPageState`
Użycie: wypełnij input wyszukiwarki i naciśnij Enter, czekając na wyniki.

## 27. Web: scroll do elementu
Pipeline: `BrowserAnalyzeDom -> BrowserScroll -> BrowserFindElements -> BrowserClickElement`
Użycie: gdy element nie jest widoczny, przewiń stronę, znajdź go i kliknij.

## 28. Web: hover menu
Pipeline: `BrowserFindElements -> BrowserHoverElement -> BrowserFindElements -> BrowserClickElement`
Użycie: najedź na menu rozwijane, znajdź nowo widoczny element i kliknij.

## 29. Web: extract links i nawigacja
Pipeline: `BrowserExtractLinks -> NavigateBrowser -> BrowserWaitForPageState`
Użycie: wyciągnij linki, wybierz logiczny URL i przejdź do niego w tej samej sesji.

## 30. Web: back po błędnej nawigacji
Pipeline: `BrowserClickElement -> BrowserWaitForPageState -> BrowserNavigateHistory`
Użycie: po błędnym przejściu użyj back/reload zamiast otwierać nową sesję.

## 31. Web: dynamic DOM
Pipeline: `BrowserClickElement -> BrowserWaitForPageState -> BrowserAnalyzeDom`
Użycie: po akcji AJAX czekaj na tekst/stan i dopiero analizuj zaktualizowany DOM.

## 32. Web: fallback JavaScript
Pipeline: `BrowserFindElements -> BrowserExecuteScript -> GetBrowserPageState`
Użycie: gdy standardowy click/value nie działa, wykonaj mały skrypt DOM i sprawdź stan.

## 33. Web: click at coordinates jako ostateczny fallback
Pipeline: `BrowserFindElements -> BrowserReadElement -> BrowserClickAtCoordinates -> GetBrowserPageState`
Użycie: użyj współrzędnych tylko po wcześniejszym odczycie położenia elementu.

## 34. Web: zamknięcie sesji
Pipeline: `GetBrowserSessionInfo -> CloseBrowserSession`
Użycie: zamknij sesję browser automation po zakończeniu testu webowego.

## 35. Web: certyfikat lokalny dev
Pipeline: `OpenBrowserSession -> BrowserWaitForPageState`
Użycie: dla HTTPS z self-signed ustaw allowInsecureCertificates=true i czekaj na gotową stronę.

## 36. Web: pobranie treści elementu
Pipeline: `BrowserFindElements -> BrowserReadElement`
Użycie: znajdź element i odczytaj jego tekst/atrybuty bez wykonywania akcji.

## 37. Pliki: inspekcja katalogu projektu
Pipeline: `DirectoryExists -> ListDirectory -> ReadTextFile`
Użycie: sprawdź katalog, wypisz zawartość i przeczytaj wskazany plik.

## 38. Pliki: bezpieczna modyfikacja pliku
Pipeline: `ReadTextFile -> ReplaceTextInFile -> ReadTextFile`
Użycie: przeczytaj plik, zmień dokładny fragment i przeczytaj ponownie dla weryfikacji.

## 39. Pliki: wygenerowanie nowego pliku
Pipeline: `CreateDirectory -> WriteTextFile -> FileExists`
Użycie: utwórz katalog, zapisz plik i potwierdź jego istnienie.

## 40. Pliki: dopisanie logu
Pipeline: `FileExists -> AppendTextFile -> ReadTextFile`
Użycie: dopisz notatkę lub wynik do pliku i odczytaj końcową zawartość.

## 41. Pliki: cleanup artefaktów
Pipeline: `ListDirectory -> DeleteFile`
Użycie: wypisz artefakty testowe i usuń konkretne pliki tymczasowe.

## 42. Pliki: cleanup katalogu tymczasowego
Pipeline: `DirectoryExists -> DeleteDirectory`
Użycie: usuń cały katalog testowy dopiero po potwierdzeniu, że to właściwa ścieżka.

## 43. Pliki + .NET: poprawka kodu po błędzie builda
Pipeline: `BuildDotNetProject -> ReadTextFile -> ReplaceTextInFile -> BuildDotNetProject`
Użycie: zbuduj projekt, odczytaj wskazany plik, popraw błąd i zbuduj ponownie.

## 44. .NET: inspekcja środowiska i projektu
Pipeline: `InspectDotNetEnvironment -> InspectDotNetProject -> ValidateDotNetProject`
Użycie: sprawdź SDK/runtime, strukturę projektu i TFM przed buildem.

## 45. .NET: nowy projekt konsolowy
Pipeline: `EnsureDotNetConsoleProject -> WriteTextFile -> BuildDotNetProject -> RunDotNetProject`
Użycie: utwórz projekt, wpisz Program.cs, zbuduj i uruchom.

## 46. .NET: smoke test CLI
Pipeline: `BuildDotNetProject -> RunDotNetProject`
Użycie: po buildzie uruchom projekt z argumentami i oceń stdout/stderr.

## 47. .NET: walidacja TFM
Pipeline: `InspectDotNetProject -> ValidateDotNetProject`
Użycie: upewnij się, że projekt ma oczekiwany TargetFramework.

## 48. .NET + Process: test aplikacji WinForms po buildzie
Pipeline: `BuildDotNetProject -> StartProcess -> ScanApplicationUnderTest`
Użycie: zbuduj aplikację desktopową, uruchom artefakt EXE i zeskanuj UI.

## 49. Command: szybkie polecenie systemowe
Pipeline: `RunCommand`
Użycie: uruchom proste polecenie cmd, gdy nie istnieje dedykowany tool wyższego poziomu.

## 50. PowerShell: diagnostyka plików/procesów
Pipeline: `RunPowerShell`
Użycie: użyj PowerShell do złożonych zapytań systemowych, których nie pokrywają FileTool/ProcessTool.

## 51. PowerShell + pliki: eksport diagnostyki
Pipeline: `RunPowerShell -> ReadTextFile`
Użycie: wygeneruj raport do pliku przez PowerShell i odczytaj go standardowym tool file.

## 52. Injection: zapis ścieżek roboczych
Pipeline: `SetInjectionValue -> ResolveInjectedText`
Użycie: zapisz często używaną ścieżkę i podstawiaj ją w późniejszych argumentach tooli.

## 53. Injection: foldery do dialogów
Pipeline: `SetInjectionValue -> ClickApplicationElement -> SelectFolderInDialog`
Użycie: zapisz folder reference/images jako injection value i użyj w SelectFolderInDialog.

## 54. Injection: cleanup danych sesji
Pipeline: `ListInjectionValues -> RemoveInjectionValue`
Użycie: sprawdź zapisane placeholdery i usuń pojedynczy nieaktualny wpis.

## 55. Injection: reset kontekstu
Pipeline: `ClearInjectionValues -> ListInjectionValues`
Użycie: wyczyść placeholdery przed nowym niezależnym zadaniem.

## 56. Injection + web login
Pipeline: `SetInjectionValue -> OpenBrowserSession -> BrowserLogin`
Użycie: zapisz login/hasło jako placeholdery i użyj ich w formularzu logowania.

## 57. Reflection: szybka inspekcja assembly
Pipeline: `InspectDotNetAssembly`
Użycie: odczytaj typy/metody/properties z DLL/EXE bez uruchamiania aplikacji.

## 58. Reflection: zawężenie do namespace
Pipeline: `InspectDotNetAssembly -> InspectDotNetAssembly`
Użycie: najpierw szeroki skan, potem drugi z namespaceFilter/typeNameFilter.

## 59. Reflection: invoke pure method
Pipeline: `InspectDotNetAssembly -> InvokeDotNetMethod`
Użycie: znajdź metodę utility/service i wywołaj ją z argumentami JSON.

## 60. Reflection: analiza EF modelu
Pipeline: `InspectDotNetAssembly -> InspectEntityFrameworkModel`
Użycie: zidentyfikuj DbContext i odczytaj encje/model EF.

## 61. Reflection + .NET build
Pipeline: `BuildDotNetProject -> InspectDotNetAssembly`
Użycie: po buildzie sprawdź wygenerowaną assembly pod kątem typów/metod.

## 62. GUI + Screenshot analysis
Pipeline: `ScanApplicationUnderTest -> AnalyzeAsync`
Użycie: po skanie z screenshotem użyj vision do semantycznego opisu stanu UI.

## 63. GUI + vision po błędzie
Pipeline: `ClickApplicationElement -> GetDesktopStateSnapshot -> AnalyzeAsync`
Użycie: po podejrzanym stanie zrób snapshot i użyj analizy obrazu do wykrycia error dialogu.

## 64. Image-only task
Pipeline: `AnalyzeImageFileAsync`
Użycie: dla zadania analizy pliku obrazu nie uruchamiaj AUT, tylko przeanalizuj wskazany obraz.

## 65. Web + screenshot analysis
Pipeline: `OpenBrowserSession -> GetBrowserPageState -> AnalyzeAsync`
Użycie: dla trudnej strony pobierz screenshot i użyj vision jako pomocniczego opisu, ale DOM traktuj jako źródło interakcji.

## 66. Historia operacyjna dla kolejnego agenta
Pipeline: `ScanApplicationUnderTest -> ClickApplicationElement -> ScanApplicationUnderTest`
Użycie: każdy krok kończ skanem, żeby następny agent dostał handle i stan UI w historii.

## 67. Tester przejmuje po Executorze
Pipeline: `Executor: ScanApplicationUnderTest -> Tester: ClickApplicationElement`
Użycie: Executor ma znaleźć handle, a Tester ma użyć go bez ponownego zgadywania po screenshotcie.

## 68. Verifier niezależny
Pipeline: `Tester: SelectFolderInDialog -> Verifier: ScanApplicationUnderTest -> AnalyzeAsync`
Użycie: Verifier sprawdza końcowy stan przez skan i screenshot, nie tylko przez opis Testera.

## 69. Brak elementu w skanie
Pipeline: `ScanApplicationUnderTest -> InspectWindowTree -> GetDesktopStateSnapshot`
Użycie: gdy szukany przycisk nie jest w ChildWindows, pogłęb drzewo i sprawdź modal/foreground.

## 70. Niepewny selector webowy
Pipeline: `BrowserFindElements -> BrowserReadElement -> BrowserClickElement`
Użycie: zawsze czytaj szczegóły niepewnego kandydata przed kliknięciem.

## 71. Niepewny handle desktopowy
Pipeline: `ScanApplicationUnderTest -> GetApplicationElementDetails -> GetElementInteractionPlan`
Użycie: przed kliknięciem niepewnego handle sprawdź szczegóły i plan interakcji.

## 72. Praca na lokalnej stronie z loginem
Pipeline: `OpenBrowserSession -> BrowserFindElements -> BrowserSetElementValue -> BrowserSetElementValue -> BrowserClickElement -> BrowserWaitForPageState`
Użycie: lokalna aplikacja webowa: znajdź formularz, wpisz dane, kliknij i czekaj na stronę docelową.

## 73. Raportowanie wyniku testu do pliku
Pipeline: `ScanApplicationUnderTest -> AnalyzeAsync -> WriteTextFile`
Użycie: po teście zapisz zwięzły raport stanu UI i wyników do pliku w workspace.

## 74. Naprawa promptów agentów
Pipeline: `ReadTextFile -> ReplaceTextInFile -> ReadTextFile`
Użycie: odczytaj prompt, zamień konkretną regułę i zweryfikuj wynik.

## 75. Porównanie stanu przed/po
Pipeline: `ScanApplicationUnderTest -> ClickApplicationElement -> ScanApplicationUnderTest`
Użycie: zbierz pierwszy i drugi skan, porównując handle, tytuły i aktywne dialogi.

## 76. Obsługa okna dialogowego bez pola tekstowego
Pipeline: `GetDesktopStateSnapshot -> InspectWindowTree -> SelectFolderInDialog`
Użycie: jeżeli dialog jest klasyczny #32770, użyj SelectFolderInDialog zamiast wpisywania tekstu.

## 77. Bezpieczne użycie SendKeys
Pipeline: `GetFocusedApplicationElement -> SendKeysToApplicationUnderTest -> ScanApplicationUnderTest`
Użycie: wyślij klawisze tylko po potwierdzeniu focusu i zawsze skanuj po akcji.

## 78. Obsługa dynamicznych przycisków MudBlazor
Pipeline: `OpenBrowserSession -> BrowserAnalyzeDom -> BrowserHoverElement -> BrowserFindElements -> BrowserClickElement`
Użycie: dla ikonowych lub hover-zależnych elementów najpierw analizuj DOM, potem hover i dopiero klik po selectorze.

## 79. Debug niedostępnego przycisku desktopowego
Pipeline: `ScanApplicationUnderTest -> MoveMouseToApplicationElement -> HitTestApplicationUnderTest -> GetApplicationElementDetails`
Użycie: gdy przycisk jest widoczny na screenie, ale scan go nie nazywa, użyj hit-testu i szczegółów elementu spod kursora.

## 80. Test aplikacji webowej z dialogiem systemowym
Pipeline: `OpenBrowserSession -> BrowserClickElement -> GetDesktopStateSnapshot -> InspectWindowTree`
Użycie: po webowym kliknięciu, które otwiera natywny dialog, przejdź z tooli browser do desktop snapshot/tree, nie otwieraj nowego procesu.

## 106. Select a folder in a classic Browse For Folder dialog
Pipeline: `ClickApplicationElement -> SelectBrowseForFolderPath -> GetDesktopStateSnapshot`
Usage: when a `Browse For Folder` / `Zaznacz folder` dialog is visible, pass the absolute `folderPath` to the dedicated tool instead of expanding tree nodes manually.

## 107. Recover when folder selection fails
Pipeline: `SelectBrowseForFolderPath -> GetDesktopStateSnapshot -> InspectWindowTree`
Usage: if the dedicated folder tool returns `Success=false`, inspect the dialog state and only then use lower-level fallback actions.
