using System.Globalization;

namespace NaxStartMenu.Services;

/// <summary>UI text in German or English, following the Windows display language.</summary>
internal static class Loc
{
    public static bool IsGerman { get; } = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de";

    public static string SearchPlaceholder => IsGerman ? "Apps durchsuchen" : "Search apps";
    public static string NoResults => IsGerman ? "Keine Apps gefunden" : "No apps found";
    public static string Open => IsGerman ? "Öffnen" : "Open";
    public static string RunAsAdministrator => IsGerman ? "Als Administrator ausführen" : "Run as administrator";
    public static string OpenFileLocation => IsGerman ? "Dateispeicherort öffnen" : "Open file location";
    public static string PinTo => IsGerman ? "An Start anheften" : "Pin to Start";
    public static string Unpin => IsGerman ? "Von Start lösen" : "Unpin from Start";
    public static string NewGroup => IsGerman ? "Neue Gruppe" : "New group";
    public static string RenameGroup => IsGerman ? "Gruppe umbenennen" : "Rename group";
    public static string SortGroup => IsGerman ? "Kacheln von A bis Z sortieren" : "Sort tiles A to Z";
    public static string RemoveGroup => IsGerman ? "Gruppe entfernen" : "Remove group";
    public static string ImportStart11 => IsGerman ? "Layout aus Start11 übernehmen (ersetzt das aktuelle)" : "Import layout from Start11 (replaces the current one)";
    public static string UndoCleanup => IsGerman ? "Entfernte Kacheln wiederherstellen" : "Restore removed tiles";
    public static string RemoveUninstalledTiles => IsGerman ? "Kacheln deinstallierter Apps entfernen" : "Remove tiles of uninstalled apps";
    public static string StartWithWindows => IsGerman ? "Mit Windows starten" : "Start with Windows";
    public static string Exit => IsGerman ? "Nax-StartMenu beenden" : "Exit Nax-StartMenu";
    public static string DropForNewGroup => IsGerman ? "Hier ablegen für eine neue Gruppe" : "Drop here for a new group";
    public static string EmptyGroup => IsGerman ? "Apps hierher ziehen" : "Drag apps here";
    public static string MissingApp => IsGerman ? "Nicht gefunden" : "Not found";
    public static string StorageDisabledNotice => IsGerman
        ? "Änderungen werden nicht gespeichert, weil kein geschützter Datenordner angelegt werden konnte. Nach einem Neustart des Menüs wird es erneut versucht."
        : "Changes are not saved because no protected data folder could be created. The menu tries again after it restarts.";
    public static string FolderMovedAsideNotice => IsGerman
        ? "Der Datenordner des Menüs war für andere Benutzer änderbar und wurde beiseitegelegt. Die Anordnung wurde von dort übernommen, prüfen Sie bitte, ob sie stimmt."
        : "The menu's data folder could be changed by other users and was moved aside. The layout was taken over from there, so please check that it is right.";
    public static string FolderMovedAsideNotTakenNotice => IsGerman
        ? "Der Datenordner des Menüs war für andere Benutzer änderbar und wurde beiseitegelegt. Die Anordnung darin wurde nicht übernommen, weil andere sie ändern konnten. Sie liegt unter {0}."
        : "The menu's data folder could be changed by other users and was moved aside. Its layout was not taken over, because others could change it. It is at {0}.";
    public static string OldLayoutNotTakenNotice => IsGerman
        ? "Die Anordnung einer älteren Version konnte nicht übernommen werden, weil {1}. Sie liegt unverändert unter {0}."
        : "The layout of an older version could not be taken over, because {1}. It is still at {0}.";
    public static string ReasonLocked => IsGerman ? "die Datei gerade von einem anderen Programm benutzt wurde" : "another program was using the file";
    public static string ReasonNoAccess => IsGerman ? "der Zugriff auf die Datei verweigert wurde" : "access to the file was denied";
    public static string ReasonDiskFull => IsGerman ? "der Datenträger voll ist" : "the disk is full";
    public static string ReasonOther => IsGerman ? "sie nicht gelesen oder gespeichert werden konnte" : "it could not be read or saved";
    public static string ChangesPausedAfterErrorNotice => IsGerman
        ? "Nach wiederholten internen Fehlern werden Änderungen nicht gespeichert, bis das Menü wieder geöffnet wird. Dann wird die gespeicherte Anordnung neu geladen."
        : "After repeated internal errors, changes are not saved until the menu is opened again. Then the saved layout is loaded again.";
    public static string RecoveredFromErrorNotice => IsGerman
        ? "Nach einem internen Fehler wurde die zuletzt gespeicherte Anordnung neu geladen. Die letzte Änderung ist möglicherweise verloren."
        : "After an internal error the last saved layout was loaded again. The last change may be lost.";
    public static string SaveFailedNotice => IsGerman
        ? "Die letzte Änderung konnte nicht gespeichert werden. Sie geht verloren, wenn das Menü neu startet."
        : "The last change could not be saved. It will be lost when the menu restarts.";
    public static string LayoutLockedNotice => IsGerman
        ? "Die gespeicherte Anordnung ist gerade von einem anderen Programm gesperrt. Änderungen werden nicht gespeichert, bis sie wieder gelesen werden kann."
        : "The saved layout is locked by another program right now. Changes are not saved until it can be read again.";

    public static string Account => IsGerman ? "Konto" : "Account";
    public static string Documents => IsGerman ? "Dokumente" : "Documents";
    public static string Downloads => "Downloads";
    public static string Music => IsGerman ? "Musik" : "Music";
    public static string Pictures => IsGerman ? "Bilder" : "Pictures";
    public static string Videos => "Videos";
    public static string Explorer => IsGerman ? "Explorer" : "File Explorer";
    public static string Settings => IsGerman ? "Einstellungen" : "Settings";
    public static string Power => IsGerman ? "Ein/Aus" : "Power";
    public static string Lock => IsGerman ? "Sperren" : "Lock";
    public static string SignOut => IsGerman ? "Abmelden" : "Sign out";
    public static string Sleep => IsGerman ? "Energie sparen" : "Sleep";
    public static string ShutDown => IsGerman ? "Herunterfahren" : "Shut down";
    public static string Restart => IsGerman ? "Neu starten" : "Restart";
}
