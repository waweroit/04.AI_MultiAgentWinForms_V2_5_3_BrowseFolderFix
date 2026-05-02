# Agent tools — funkcje według services

Format: `funkcja(argumenty)` — krótki opis użycia. Argumenty w `ToolCall.Arguments` są stringami; wartości bool/int są parsowane z tekstu.

## ProcessToolService

- `StartProcess(string filePath, string arguments, string workingDirectory, string trackProcess, string useShellExecute, string createNoWindow, string verb)` — uruchamia nowy proces/aplikację z podanej ścieżki lub komendy i opcjonalnie zapisuje PID jako proces śledzony.
- `StopProcess(string pid)` — zatrzymuje proces po PID, najpierw próbując zamknąć proces śledzony przez service.
- `ListTrackedProcesses()` — zwraca listę procesów uruchomionych i śledzonych przez `StartProcess(trackProcess=true)`.

## InteractiveAppTestToolService

- `RunInteractiveAppTest(string filePath, string arguments, string workingDirectory, string timeoutMs, string sendKeys, string waitBeforeKeysMs, string waitAfterKeysMs, string waitForExitAfterKeysMs, string captureScreenshot, string screenshotPath, string includeChildWindows, string maxChildren)` — uruchamia aplikację desktopową, opcjonalnie wysyła klawisze i zwraca skan okna oraz screenshot.
- `ScanApplicationUnderTest(string filePath, string pid, string processName, string windowTitleContains, string includeChildWindows, string captureScreenshot, string screenshotPath, string bringToFront, string maxChildren)` — wykrywa lub uruchamia AUT, aktywuje okno i zwraca główne okno, aktywne okno, top-level windows oraz child controls z handle.
- `SendKeysToApplicationUnderTest(string keys, string filePath, string pid, string handle, string waitBeforeKeysMs, string waitAfterKeysMs, string rescanAfterSend, string includeChildWindows, string captureScreenshot, string screenshotPath, string maxChildren)` — wysyła sekwencję klawiszy do głównego okna albo wskazanego handle i opcjonalnie wykonuje ponowny skan.
- `GetApplicationElementDetails(string handle, string filePath, string pid, string maxItems)` — pobiera szczegóły elementu GUI po handle, w tym tekst, klasę, pozycję i elementy podrzędne.
- `ClickApplicationElement(string handle, string filePath, string pid, string mouseButton, string doubleClick, string bringToFront, string waitAfterClickMs, string rescanAfterClick, string includeChildWindows, string captureScreenshot, string screenshotPath, string maxChildren)` — klika wskazany element GUI po handle, preferując automatyzację strukturalną, a potem opcjonalnie wykonuje rescan i screenshot.
- `SetApplicationElementText(string handle, string text, string filePath, string pid, string clearExisting, string waitAfterSetMs, string rescanAfterSet, string includeChildWindows, string captureScreenshot, string screenshotPath, string maxChildren)` — ustawia tekst w polu edycyjnym po handle i opcjonalnie potwierdza zmianę skanem.
- `SelectApplicationElementItem(string handle, string itemText, string itemIndex, string filePath, string pid, string waitAfterSelectMs, string rescanAfterSelect, string includeChildWindows, string captureScreenshot, string screenshotPath, string maxChildren)` — wybiera pozycję w ComboBox/ListBox/ListView po tekście albo indeksie.
- `SelectFolderInDialog(string folderPath, string filePath, string pid, string handle, string selectionStrategy, string confirmSelection, string waitAfterSetMs, string waitAfterConfirmMs, string rescanAfterAction, string includeChildWindows, string captureScreenshot, string screenshotPath, string maxChildren)` — obsługuje klasyczny modal `Browse for Folder`, ustawia folder przez protokół dialogu i opcjonalnie klika OK.
- `InspectWindowTree(string filePath, string pid, string handle, string maxDepth, string maxChildrenPerNode)` — buduje hierarchiczne drzewo okna od wskazanego handle albo najlepszego okna procesu.
- `GetDesktopStateSnapshot(string filePath, string pid, string captureScreenshot, string screenshotPath, string maxCandidates, string bringToFront)` — zbiera stan pulpitu, foreground window, kandydatów okien i opcjonalny screenshot.
- `GetFocusedApplicationElement(string filePath, string pid)` — zwraca aktualnie sfokusowany element należący do procesu aplikacji, jeśli taki istnieje.
- `GetElementInteractionPlan(string handle, string filePath, string pid)` — analizuje element po handle i sugeruje bezpieczny sposób interakcji, np. invoke, value pattern albo mouse click.
- `MoveMouseToApplicationElement(string handle, string filePath, string pid, string xRatio, string yRatio)` — przesuwa kursor do wnętrza elementu wskazanego handle, z pozycją relatywną x/y.
- `HitTestApplicationUnderTest(string filePath, string pid, string x, string y)` — sprawdza, jaki element aplikacji znajduje się pod wskazanymi współrzędnymi ekranu albo aktualnym kursorem.
- `WaitForApplicationState(string filePath, string pid, string expectedWindowTitleContains, string expectedFocusedHandle, string timeoutMs, string pollIntervalMs, string captureScreenshot, string screenshotPath)` — czeka aż aplikacja osiągnie oczekiwany tytuł okna lub fokus i zwraca snapshot po sukcesie albo timeout.

## BrowserAutomationToolService

- `OpenBrowserSession(string url, string sessionId, string allowInsecureCertificates, string width, string height, string waitForReadyMs, string captureScreenshot, string screenshotPath)` — otwiera albo ponownie używa sesji WebView2 dla wskazanego URL i zwraca SessionId oraz stan strony.
- `NavigateBrowser(string sessionId, string url, string waitForReadyMs, string captureScreenshot, string screenshotPath)` — nawiguje istniejącą sesję przeglądarki do nowego URL i zwraca aktualny PageState.
- `GetBrowserPageState(string sessionId, string captureScreenshot, string screenshotPath)` — pobiera URL, tytuł, readyState, tekst/DOM summary oraz opcjonalny screenshot bieżącej strony.
- `GetBrowserSessionInfo(string sessionId)` — zwraca metadane istniejącej sesji browser automation, w tym URL, tytuł i aktywność.
- `BrowserFindElements(string sessionId, string query, string maxResults, string captureScreenshot, string screenshotPath)` — wyszukuje elementy DOM według selektora, tekstu lub heurystyki i zwraca kandydatów do akcji.
- `BrowserReadElement(string sessionId, string selector, string elementId, string captureScreenshot, string screenshotPath)` — czyta szczegóły pojedynczego elementu DOM wskazanego selektorem albo elementId.
- `BrowserExtractLinks(string sessionId, string query, string maxResults, string captureScreenshot, string screenshotPath)` — ekstrahuje linki ze strony, opcjonalnie ograniczając wyniki do pasującego tekstu lub selektora.
- `BrowserClickElement(string sessionId, string selector, string elementId, string text, string waitAfterClickMs, string captureScreenshot, string screenshotPath)` — klika element DOM po selector, elementId albo tekście i zwraca nowy PageState.
- `BrowserClickAtCoordinates(string sessionId, string x, string y, string waitAfterClickMs, string captureScreenshot, string screenshotPath)` — klika konkretny punkt w widoku przeglądarki jako fallback, gdy stabilny selector nie wystarcza.
- `BrowserHoverElement(string sessionId, string selector, string elementId, string text, string waitAfterHoverMs, string captureScreenshot, string screenshotPath)` — wykonuje hover na elemencie DOM, przydatny do menu, tooltipów i elementów ukrytych.
- `BrowserExecuteScript(string sessionId, string script, string captureScreenshot, string screenshotPath)` — wykonuje JavaScript w kontekście strony i zwraca wynik skryptu oraz PageState.
- `BrowserSetElementValue(string sessionId, string selector, string elementId, string value, string clearExisting, string waitAfterSetMs, string captureScreenshot, string screenshotPath)` — ustawia wartość pola input/textarea/select przez DOM i wysyła zdarzenia input/change.
- `BrowserSelectOption(string sessionId, string selector, string elementId, string optionText, string optionValue, string optionIndex, string waitAfterSelectMs, string captureScreenshot, string screenshotPath)` — wybiera opcję w elemencie select po tekście, value albo indeksie.
- `BrowserWaitForPageState(string sessionId, string expectedUrlContains, string expectedTitleContains, string expectedTextContains, string timeoutMs, string pollIntervalMs, string captureScreenshot, string screenshotPath)` — czeka aż strona osiągnie oczekiwany URL, tytuł lub tekst i zwraca finalny PageState.
- `BrowserLogin(string sessionId, string username, string password, string usernameSelector, string passwordSelector, string submitSelector, string waitAfterLoginMs, string captureScreenshot, string screenshotPath)` — wykonuje typowy login webowy przez wypełnienie pól użytkownika i hasła oraz kliknięcie submit.
- `BrowserSendKeys(string sessionId, string keys, string selector, string elementId, string waitAfterKeysMs)` — wysyła klawisze do strony albo wskazanego elementu, np. Enter, Tab lub skróty klawiaturowe.
- `BrowserScroll(string sessionId, string direction, string amount, string selector, string captureScreenshot, string screenshotPath)` — przewija stronę albo kontener DOM w dół, górę, lewo lub prawo i zwraca PageState.
- `BrowserNavigateHistory(string sessionId, string direction)` — wykonuje `back`, `forward` albo `reload` w historii przeglądarki.
- `BrowserAnalyzeDom(string sessionId, string captureScreenshot, string screenshotPath)` — analizuje DOM i zwraca skondensowaną listę istotnych formularzy, przycisków, linków i tekstów.
- `CloseBrowserSession(string sessionId)` — zamyka sesję WebView2 i zwalnia jej stan runtime.

## FileToolService

- `ReadTextFile(string path)` — czyta plik tekstowy UTF-8 z workspace i zwraca jego zawartość.
- `WriteTextFile(string path, string content)` — zapisuje podaną treść do pliku, nadpisując istniejącą zawartość.
- `AppendTextFile(string path, string content)` — dopisuje tekst na końcu istniejącego albo nowego pliku.
- `FileExists(string path)` — sprawdza, czy wskazany plik istnieje w dozwolonym workspace.
- `DirectoryExists(string path)` — sprawdza, czy wskazany katalog istnieje w dozwolonym workspace.
- `CreateDirectory(string path)` — tworzy katalog wraz z brakującymi katalogami nadrzędnymi.
- `DeleteDirectory(string path)` — usuwa katalog rekurencyjnie wraz z całą zawartością.
- `CreateFile(string path, string content)` — tworzy plik z opcjonalną treścią, tworząc wcześniej katalog nadrzędny.
- `DeleteFile(string path)` — usuwa wskazany plik, jeśli istnieje.
- `ListDirectory(string path)` — listuje pliki i katalogi bezpośrednio we wskazanym katalogu.
- `ReplaceTextInFile(string path, string oldText, string newText)` — zastępuje dokładne wystąpienie oldText w pliku przez newText.

## CommandToolService

- `RunCommand(string command, string workingDirectory, string timeoutMs)` — uruchamia polecenie przez `cmd.exe` w podanym katalogu i zwraca exit code, stdout oraz stderr.

## PowerShellToolService

- `RunPowerShell(string script, string workingDirectory, string timeoutMs)` — uruchamia skrypt PowerShell bez profilu i zwraca exit code, stdout oraz stderr.

## DotNetProjectToolService

- `InspectDotNetProject(string path | projectPath)` — analizuje projekt lub katalog .NET, wykrywając csproj, TFM, pliki źródłowe i artefakty builda.
- `InspectDotNetEnvironment()` — zwraca zainstalowane runtime i SDK .NET z poleceń `dotnet --list-runtimes` oraz `dotnet --list-sdks`.
- `EnsureDotNetConsoleProject(string path | projectPath | projectDirectory, string projectName, string targetFramework, string implicitUsings, string nullable, string forceProgramCs, string useTopLevelStatements)` — tworzy lub naprawia minimalny projekt konsolowy .NET z csproj i opcjonalnym Program.cs.
- `BuildDotNetProject(string path | projectPath, string configuration, string timeoutMs)` — buduje projekt .NET poleceniem `dotnet build` i zwraca log oraz inspekcję projektu.
- `RunDotNetProject(string path | projectPath, string programArguments | arguments, string timeoutMs)` — uruchamia projekt przez `dotnet run` i zwraca stdout oraz stderr procesu.
- `ValidateDotNetProject(string path | projectPath, string expectedTargetFramework)` — waliduje podstawową strukturę projektu .NET i opcjonalnie oczekiwany TargetFramework.

## InjectionToolService

- `SetInjectionValue(string key, string value)` — zapisuje wartość pod kluczem do późniejszego użycia jako placeholder `{{key}}` w argumentach tooli.
- `GetInjectionValue(string key)` — odczytuje pojedynczą wartość injection po kluczu.
- `ListInjectionValues()` — listuje wszystkie aktualnie zapisane wartości injection.
- `RemoveInjectionValue(string key)` — usuwa jedną wartość injection po kluczu.
- `ClearInjectionValues()` — czyści wszystkie wartości injection z pamięci service.
- `ResolveInjectedText(string text)` — podmienia placeholdery `{{key}}` w tekście na wartości zapisane w InjectionToolService.

## ReflectionToolService

- `InspectDotNetAssembly(string assemblyPath, string includeNonPublic, string maxTypes, string maxMembers, string typeNameFilter, string namespaceFilter, string includeMethods, string includeProperties, string includeFields, string includeEvents)` — ładuje assembly .NET izolowanie i zwraca typy oraz wybrane members bez uruchamiania aplikacji GUI.
- `InvokeDotNetMethod(string assemblyPath, string typeName, string methodName, string constructorArgumentsJson, string methodArgumentsJson, string parameterTypeNamesJson)` — wywołuje metodę .NET przez refleksję na typie statycznym albo instancji z argumentami JSON.
- `InspectEntityFrameworkModel(string assemblyPath, string dbContextType, string constructorArgumentsJson, string maxEntities)` — próbuje odczytać model Entity Framework z DbContext i zwrócić encje oraz properties.

## ScreenshotAnalysisService

- `AnalyzeAsync(string screenshotPath, string taskText, string executablePathHint, string agentName, string toolName)` — analizuje screenshot aplikacji przez provider vision i zwraca opis stanu UI, błędów, dialogów oraz sugerowaną akcję.
- `AnalyzeImageFileAsync(string imagePath, string taskText, string agentName)` — analizuje dowolny plik obrazu przez model vision bez powiązania z konkretnym tool call.

- `SelectBrowseForFolderPath(string folderPath, string pid, string filePath, string handle, string dialogTitleContains, string confirmSelection, string waitForDialogMs, string waitAfterSelectionMs, string waitAfterConfirmMs, string rescanAfterAction, string captureScreenshot)` — robustly selects an absolute folder path in a classic `Browse For Folder` dialog; it first uses `BFFM_SETSELECTIONW`, verifies the selected tree item, then falls back to UIA visible-tree selection before clicking OK.
