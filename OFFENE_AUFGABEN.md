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
Alle Json wie diese json["type"] = MyClassId; zu json.Set (Hilfemethode) ändern.

Alle  public void ParseJson(JsonObject json) 
Alle Aufrufe so apassen, das sie ohne If auskommen uns sinngemäß so aufgerufen werden. Also mit Default Wert
KeyName = json.GetString("key", KeyName);

Alle json Keys in kleinschreibung.

## Aufgabe
Ich denke, LogData ist nicht mehr nötig und einfach zu ersetzen.
Was meinst du?

## Aufgabe
Ist in TableViewForm ZWEIMAL der Tab mit gleichen Namen, geht das umschalten nicht.

## Aufgabe
Umbennennen in Explorer Soll eine Textbox IM angezeigten Explorer Fenster gehen.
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
ControlStrategies benötigen einen Check, ob sie Multiline Unterstützen.
Dann muss der ColumnEditor bei Inkonsistenz einen Fehler ausgeben.

## Aufgabe
Mache CellCollection als Statisch. Verlager das Dictionory in das RowItem. Key: ColumnEditor

## Aufgabe (WICHTIG)
FragmentEventExtension muss entfernt werden:
FragmentEventExtension verstehe ich nicht. Es sollen ganz einfach die ausgelösten Events des Childs von Parent aboneriert werdem-

Zusätzlich soll das Parent  das Dispose vom Child abbniren und die Verbindung dann kappen.
Aber alles ohneneuer klassen FragmentEventExtension, FragmentRegistration und ohne     private static readonly Dictionary<IFragmentStoreable, ParentRegistration> Registered = [];

## Aufgabe
Der Befehl geht nicht, es kommt die meldung Der Befehl 'String(numeral)' ist in diesem Skript nicht erlaubt.
var tlg = [string(K200_B_08_RAND01);string(K200_B_08_RAND02),string(K200_B_08_RAND03),string(K200_B_08_RAND04)]

Das geht aber: var x = string(K200_B_08_RAND01);

## Aufgabe
füge eine Prüfung hinzu, die bei List Element Variablen wie SP01 verbietet.

## Aufgabe
Mach VarTemp als ScriptCommand.
Legt die Variable an, wenn nicht vorhanden. Wenn vorhanden, wird der Befehl ignoriert.


## Aufgabe
Aufräumen von Fragmenten in einen Eigenen Prozess

## Aufgabe
Komplettieren von Tabellen in einen eignenen Prozess

## Aufgabe
Wenn Scripte ausgeführt werden, wird in TableView der filter zurückgesetzt.
Besonders bei Zeilenfiltern in TableViewForm ist es mir aufegfallen

## Aufgabe
Das Undo in TableView repariren, dass es mit dem neuen TableFileNew funktioniert

## Aufgabe
Tablechunk, TableFragment und TableFile löschen

## Aufgabe
Mach das Undo und chunk insight so, dass nicht pro Stufe eine Zeile gezeigt wird, sondern kombiniert.
Beispiel:
Spalte [Name] -> Multiline

## Aufgabe
werden bei CFO und BCR die Dateien richtig komplettiert

## Aufgabe
Ergänze den TableConverter, dass auch CFO und BCR automatisch konvertiert

## Aufgabe
Einen Chache Ordner definieren, wo SaveableFiles schneller geladen werden können

## Aufgabe
Einzigartig / Nicht einziartig Filter über TableView sollen alls 2 Sekunden einen Fortschritt ausgeben.

## Aufgabe
Führe bei Scripten eine neue Messung ein: Ob ein Befehl benutzt wird, der den Benutzer wirklich stört.

## Aufgabe
Führe bei Scripten eine neue Messung ein: wie viele Invalidierte Zeilen im Script durschnittlich erstellt werden.

## Aufgabe
Scripte, die den benutzer nicht stören, sollen ständig in einem separaten Prozess ausgeführt werden.

## Aufgabe
Führe eine Maximaldauer von Scripten ein, die ausgeführt werden darf. Die Maximaldauer wird pro Script mit 1,5 Multiplizert, wenn es den benuzter nicht stört.
Nicht gespeichert, nur ein globales Property in Sctipt. Automatische Prozesse führen das Scrpit einfach nicht aus, wenn es zu lange dauert.
Startet ein benutzer ein Script manuell, kommt eine Warnung, ob das wirklich gemacht werden soll mit Zeitangabe. Ein Ähnlicher Dialog ist schon vorhanden
Will der invalidatet Row manager loslegen, überschlage die Zeit aller Zeilen. Jedes mal. Wenn die zeit über der Toleranz ist, frag nach. und pausiere den manager.
Die zeilen nicht aus dem Manager löschen. Und dann für 10 Minten nix tun. kleines Hintertürchen, wenn einer davon unter der Toleranz benötigt, führee den einen aus, bevor die Frage kommt.

## Aufgabe
SenderConrolItem: Manche generieren einen ausgehenden Filter. Mach eine neue Option, dass doppelte automatisch repariert werden können, ähnlich wie es bei den Unique Definitionen schon ist.

## Aufgabe
Automatische Scripte dürfen nicht loslegen, solange eine Tabelle geladen / gespeichert wird und 30 Sekunden danach.
Auch Maus Bewegungen 30 Skunden pause. das ist schon implementiert.

## Aufgabe
Werden chunks nachgeladen, ändert die TableView nicht die Splatenbreite

## Aufgabe
Speichern unter im TableViewForm geht nicht mehr. Es erscheint kein Dialog.

## Aufgabe
TableFileNew haben keinen Editor



