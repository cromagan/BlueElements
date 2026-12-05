## Aufgabe
FlexiControl — Enabled-Pattern bereinigen
`new bool Enabled` versteckt das Base-Property. Das soll aufhören.

## Aufgabe
FlexiControlForProperty — Typsicheres Value
Die Switch-Kaskaden in `SetValueFromProperty()` und `FillPropertyNow()` durch generische Konvertierung ersetzen.


## Aufgabe
In allen Klassen, die von ParseableItem erben, müssen die Setter der Properties, die über FlexiControlForProperty gebunden werden, OnPropertyChanged(nameof(PropertyName)) aufrufen, damit der automatische Refresh über INotifyPropertyChanged funktioniert.
		
##Aufgabe
Wird ein button mit OptionText Design angeklickt, wird er kurz deaktivuert und wieder aktiviert. Der Text-Aufbau dauert sehr lange.

##Aufgabe
Entferne DisposingEvent und ersetze IDisposableExtendedWithEvent dich IDisposableExtended
Entferne OnColumnDisposed
Der Code muss trotzdem noch funktionieren
 
##Aufgabe
ListItem, PadItems, Renderer, Cells, ExtChar kommt mir seltsam vor. Als ob die zusammengehören würden. Also ob man sie zusammenlegen könnte.
Besonders, weil fast jedes Control ein Listitem oder anders rum ein CellItem anzeigen kann.
Analysiere:
 - Kann man eins oder mehr zusammenlegen?
 - Kann man gemeinsame Interfaces definieren?
 
##Aufgabe
Schau dir mal das an, das ist alt und unnötig, oder?
    [DefaultValue(0)]
    public new int TabIndex {
        get => 0;
        set => base.TabIndex = 0;
    }

    /// <summary>
    /// Benötigt, dass der Designer das nicht erstellt
    /// </summary>
    [DefaultValue(false)]
    public new bool TabStop {
        get => false;
        set => base.TabStop = false;
    }

##Aufgabe
Alle Filter aus nur enablend wenn es sich rentiert

##Aufgabe:
Kann man  object? Object { get; set; } aus ScriptEditorGeneric entfernen und anders lösen?

##Aufgabe
Der Editor von QuickImage muss überarbeitet werden und von EditorEasy abgeleitet werden.

##Aufgabe
**InputItem-Konsistenz in IIsEditor-Implementierungen**
- Auf EditorEasy umstellen: ColumnEditor, TableScriptEditor, TableHeadEditor, ConnectedFormulaEditor, TableViewForm

##Aufgabe
UpdateList in TableScriptEditor nutzt ein zweistufiges System.
Mach ein neues Interface: ICategory
EventScript soll das implementiern und UpdateList in Listboxen das automatisch berücksichtigen
ColumnItem auch (eine Kombi aus Überschrift 1,2,3)
ContextmenuItemns auch

##Aufgabe
Spalten-Verlinkung muss ein EditorEasy werden:
Mache einen LinkedCell Editor und tu ihn Richtig in den HeadEditor einbetten.

##Aufgabe
Logik zur Thread-Synchronisierung (Invoke) und Logik zur Vererbung (virtual) gehören niemals in dieselbe Methode.

##Aufgabe
TableViewWithFilters diese Events bubbeln lassen
                tbold.Loaded -= Tb_Loaded;
                tbold.InvalidateView -= Tb_InvalidateView;
			
##Aufgabe		
TableViewWithFilters	
protected Controls.TableViewWithFilters TableView;
private machen!

##Aufgabe
Wird ein Formular mit einer Row befüllt, und das Formular ist nicht angezeigt worden, kommt bei Visible dann keine Anzeige

##Aufgabe
Pens und Brushes etc. von Lock umstellen auf
private static readonly ThreadLocal<Dictionary<string, Pen>> _threadPens = 
    new(() => new Dictionary<string, Pen>());

##Aufgabe
Parellelle ForEach optimieren:
Anstelle von Locks das Ergebnis merken und außerhalb zusammenfügen

##Aufgabe
Trotz Freeze müssen Scripte, die nix ändern, ausgeführt werden.

##Aufgabe
Befehle wie Import Linked liefern Feedback in Form einer Fehlermeldung im Ausgabelog des Editors.
Ergänze, dass Klickbare Felder zurückgegeben werden. Im Falle von ImportLinked, soll eine TableView mit der Filterung aufgehen.

##Aufgabe
Alle IEditable müssen PropertyChanged unterstützen, so dass der Editor sofort den OK-Button bei Fehlern deaktiviern kann.

##Aufgabe
Suche nach der nächsten Interfaces-Extenssiond und baue diese direkt in das Interface ein. Der Code stammt aus alter Frameworks Zeit uns ist veraltet.

##Aufgabe
Suche in der nächsten Datei nach Propertys, bei denen der Setter durch init ersetzt werden kann.
Ergänze die bereits geprüfte Datei hier und ignoriere diese:

##Aufgabe
Setze Inline Deklartionen ein, wo geht.  Ich meine so: ... is {} x. Oder auch mit den Typen

##Aufgabe
Überprüfe Tulples, String und Bool Rückgaben, ob diese Durch OperationResult verbessert werden können.

##Aufgabe
Mach eine Datei mit MagicStrings und mache alle Rückgaben mit den neuen Magic-Strings.
Beachte, dass Mehrsprachigkeit gewahrt sein muss und benutze bei bedarf {0} {1}

##Aufgabe
Führe die Aufgaben nacheinander durch:
1) Alle normalen Disposes auf IDisposedExtendeded umschreiben
2) IDisposedExtendeded umschreiben auf Atomic Lock:
       if (Interlocked.CompareExchange(ref _isDisposedFlag, 1, 0) != 0) { return; }
3) Alle Events auf null setzen im Dispose Pattern
4) Elemente, die ebenfalls Disposed werden können, disposen (Beispiel: TextboxWithSuggestions disposed die innere Textbox)
5) obsolete Deabbonements entfernen (Wenn der innere Dispose das erledigt)

##Aufgabe
Entferne DisposingEvent und ersetze IDisposableExtendedWithEvent dich IDisposableExtended
 
##Aufgabe
Entferne alle Using Zuweisungen wie: using AsciiKey = BlueControls.Enums.AsciiKey; und qualifiziere sie voll
Entferne alle Usings: System.Windows.Forms;  und qualifiziere sie voll

##Aufgabe
Finde stellen, wo  die Dreierabfrage sinn mach
if (Generic.Ending || IsDisposed || Disposing) { return; }
und ergänze diese

##Aufgabe
CanDoFeedback, DoItFeedback, DoItWithEndedPosFeedback, ScriptEndedFeedback, SplittedAttributesFeedback kann man das SINNVOLL zusammenlegen?

##Aufgabe
Alle ListItemAbstract Ableitungen komplett entfernen. Nur noch ein List-Item. Das aussehen wird durch die (vorhandenen) Renderer gemacht. Evtl. die Renderer erweitern. Evtl. neue Renderer einrichten.

##Aufgabe
Varibalen werden oft so ~variable~ angegeben. Mach einen neuen ExtTextBausetein für Spalten.

## Aufgabe
Umbennenen in Explorer Soll eine Textbox IM angezeigten Explorer Fenster gehen.
Zudem fehlt der Befehl Neuer Ordner
Und F2, F5 und Entfernen muss funktionieren

## Aufgabe
Prüfe die OnLoaded Logik von Tabellen.
TableFragments wirft ein "First=false" (BeSureUptoDate) vor dem ersten echten Laden.
Brauchen wir OnLoaded wirklich oder kann man das sogar wegkürzen?

## Aufgabe
IInputFormat um eine `TextCase`-Eigenschaft ergänzen (None/Upper/Lower/Title), die die Groß-/Kleinschreibung bei der Eingabe erzwingt.
Alle TextBox-basierten Controls (insb. `TextBox`, `TextBoxSuggestions`, `FlexiControl`) müssen dies bei der Eingabe und beim `AfterEdit` berücksichtigen.

## Aufgabe
Manche Benutzer einstellungen nutzen einen Bildcode. bette den QuickImage-Editor ein

## Aufagbe
mache weitere optimerungen des Buttons "Tabelle optimieren"

## Aufgabe
ScriptStrategyControl.
Wie schaffe ich es, dass je nach TableView ein anderes Script ausgeführt wird?
Ich will im Script irgendwie Feldvariablen benutzen. Aber die werden von einem anderen Ort gesetzt.

## Aufgabe
Mache CellCollection als Statisch. Verlager das Dictionory in das RowItem. Key: ColumnEditor

## Aufgabe
Aufräumen von Fragmenten in einen Eigenen Prozess

## Aufgabe
Komplettieren von Tabellen in einen eignenen Prozess

## Aufgabe
Einen Chache Ordner definieren, wo SaveableFiles schneller geladen werden können

## Aufgabe
Einzigartig / Nicht einziartig Filter über TableView sollen alls 2 Sekunden einen Fortschritt ausgeben.

## Aufgabe
Scripte, die den benutzer nicht stören, sollen ständig in einem separaten Prozess ausgeführt werden.

## Aufgabe
Speichern unter im TableViewForm geht nicht mehr. Es erscheint kein Dialog.

## Aufgabe
mache ich den Skript Editor zu, dann wird die TableViewForm ansicht nicht aktualisierz

## Aufgabe
Kompllettiuerung von Fragmenten zu Snaps löscht ab und zu alle Spalten!
Zeilen gehen auch irgendwie verloren

## Aufgabe
Stimmt KeyCollection? Werden die Schlüssel richtig geschrieben und wieder gelesen?
Ich habe den Eindruck, da gehen daten verloren.

## Aufgabe
Mach eine Kontrolle beim Komplettieren rein:
Ohne Spalten oder ohne Zeilen darf kein neure Snap gemacht werden. Natürlich, wenn ursprrünglich welche vorhanden waren.

## Aufgabe
Der maus jiggler klappt nicht

## Aufgabe
Die Konverierrotune so abändern, dass nur Ordner mit alten Chunk Dateien durchorstet und angezeigt werden.

## Aufgabe
Combobox darf nicht für Multiline verwendet werden

## Aufgabe
TableViewForm, Kontextmenu Eintrag: Mit Textfeld bearbeiten (natürlich wo es möglich ist)

## Aufgabe
IFragmentStoreable 
 internal string LoadedVersion { get; private set; }
 und Version einbauen aus Table entfrnen
 
 und in den Head die Version als feste Variable speichern.
 
## Aufgabe
        Unlocked = _globalShowPass is not { Length: > 0 };
		und pass IFragmentStoreable einbauen und  aus Table entfrnen
 
 und in den Head die Version als feste Variable speichern.

## Aufgabe  
KeyedColletin: Add, Remove, Clear, etc immer einen Comment anfordern und diesen mitspeichern.


## Aufgabe
    public  void MasterMe() {
        if (Saveable is { } saveable) {
            if (!saveable.DataFreshEnough) { return; }

            saveable.MasterMe();
        }

        RowCollection.WaitDelay = 0;
        TemporaryTableMasterUser = UserName;
        TemporaryTableMasterTimeUtc = DateTime.UtcNow.ToString5();
        TemporaryTableMasterApp = Develop.AppExe();
        TemporaryTableMasterMachine = Environment.MachineName;
        TemporaryTableMasterId = MyId;
    }
	
	
	Nach SaveableFile
	

## Aufgabe
SaveableFile in Table und BeCreative / Connected Formula private machen.



   

