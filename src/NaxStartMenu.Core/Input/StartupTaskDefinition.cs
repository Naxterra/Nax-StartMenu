using System.Xml.Linq;

namespace NaxStartMenu.Core.Input;

/// <summary>Changes the logon trigger while preserving the task used for manual elevation.</summary>
public static class StartupTaskDefinition
{
    private static readonly XNamespace s_ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    public static bool StartsAtLogon(string xml)
    {
        XDocument document = XDocument.Parse(xml);
        return document.Root?.Element(s_ns + "Settings")?.Element(s_ns + "Enabled")?.Value != "false"
            && document.Descendants(s_ns + "LogonTrigger").Any(trigger => trigger.Element(s_ns + "Enabled")?.Value != "false");
    }

    public static string SetStartsAtLogon(string xml, bool enabled)
    {
        XDocument document = XDocument.Parse(xml);
        XElement task = document.Root ?? throw new FormatException("The scheduled task is empty.");
        if (task.Name != s_ns + "Task") throw new FormatException("The scheduled task has an unexpected format.");
        List<XElement> triggers = task.Descendants(s_ns + "LogonTrigger").ToList();
        if (triggers.Count == 0) throw new FormatException("The scheduled task has no logon trigger.");
        foreach (XElement trigger in triggers)
        {
            XElement? flag = trigger.Element(s_ns + "Enabled");
            if (flag is null)
            {
                flag = new XElement(s_ns + "Enabled");
                if (trigger.Element(s_ns + "UserId") is { } user) user.AddBeforeSelf(flag);
                else trigger.Add(flag);
            }
            flag.Value = enabled ? "true" : "false";
        }
        XElement settings = task.Element(s_ns + "Settings") ?? throw new FormatException("The scheduled task has no settings.");
        settings.SetElementValue(s_ns + "Enabled", "true");
        return document.ToString();
    }
}
