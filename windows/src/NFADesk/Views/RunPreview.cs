using Avalonia;
using Avalonia.Controls;
using NFADesk.Core;

namespace NFADesk.Views;

public sealed class RunPreview : UserControl
{
    public RunPreview()
    {
        var serials = Enumerable.Range(12, 5).Select(number => $"EX1-{number:0000}").ToArray();
        var items = serials.Select(serial => new InventoryItem(serial, serial, "suppressor", "9mm", "6.62",
            "queued", "", "", "", "", "", "EX1 9MM", false, "", "EX1 9MM")).ToArray();
        var run = new ActiveRun(RunKind.File, serials);
        run.Job.Replay(Lines);

        var heading = new Border
        {
            Padding = new Thickness(22, 11), Background = RunParts.Panel,
            Child = RunParts.Stack(3, RunParts.Text("Run preview", 15, true),
                RunParts.Text("Example Family Trust · sample data", 12, quiet: true))
        };
        DockPanel.SetDock(heading, Dock.Top);
        Content = new DockPanel
        {
            Children =
            {
                heading, new RunModeView(run, items, () => (TopLevel.GetTopLevel(this) as Window)?.Close(),
                    _ => { }, _ => { }, () => Stop(run.Job), (id, _) => Answer(run.Job, id), preview: true)
            }
        };
    }

    private static void Stop(FilingJob job)
    {
        if (!job.Running) return;
        job.StopRequested = true;
        job.Finished(1);
    }

    private static void Answer(FilingJob job, int id) => job.Receive($$"""{"t":"answered","id":{{id}}}""");

    internal static string[] Lines { get; } =
    [
        """{"t":"phase","name":"stamp"}""",
        """{"t":"stamped","serial":"EX1-0012","people":1}""",
        """{"t":"stamped","serial":"EX1-0013","people":1}""",
        """{"t":"stamped","serial":"EX1-0014","people":1}""",
        """{"t":"stamped","serial":"EX1-0015","people":1}""",
        """{"t":"stamped","serial":"EX1-0016","people":1}""",
        """{"t":"event","kind":"info","text":"Prepared 5320.23 PDFs for Jane Doe · Example Family Trust"}""",
        """{"t":"phase","name":"browser"}""",
        """{"t":"event","kind":"row","serial":"EX1-0012","caliber":"9mm"}""",
        """{"t":"event","kind":"section","name":"Applicant type"}""",
        """{"t":"event","kind":"section","name":"Intended use"}""",
        """{"t":"event","kind":"section","name":"Application"}""",
        """{"t":"event","kind":"section","name":"Applicant"}""",
        """{"t":"event","kind":"expect","label":"Trust","want":"Example Family Trust","got":"Example Family Trust","ok":true}""",
        """{"t":"event","kind":"expect","label":"Responsible person","want":"Jane Doe","got":"Jane Doe","ok":true}""",
        """{"t":"event","kind":"section","name":"Responsible person"}""",
        """{"t":"event","kind":"section","name":"Responsible person 2"}""",
        """{"t":"event","kind":"section","name":"CLEO"}""",
        """{"t":"event","kind":"section","name":"Firearm: manufacturer"}""",
        """{"t":"event","kind":"section","name":"Firearm: details"}""",
        """{"t":"event","kind":"expect","label":"Serial","want":"EX1-0012","got":"EX1-0012","ok":true}""",
        """{"t":"event","kind":"expect","label":"Caliber","want":"9mm","got":"9mm","ok":true}""",
        """{"t":"event","kind":"section","name":"Firearm: supporting documents"}""",
        """{"t":"event","kind":"info","text":"Trust document and Jane Doe's stamped 5320.23 uploaded and verified"}""",
        """{"t":"event","kind":"section","name":"Trust document"}""",
        """{"t":"event","kind":"section","name":"Read-back check"}""",
        """{"t":"event","kind":"section","name":"Certify"}""",
        """{"t":"event","kind":"banner","text":"Signed & submitted. In the browser: enter the 6-digit code from your email and click Verify, then enter your eForms PIN and click Submit. Waiting up to 15 min..."}""",
        """{"t":"event","kind":"done","serial":"EX1-0012","number":"2026-EXAMPLE-0012"}""",
        """{"t":"event","kind":"row","serial":"EX1-0013","caliber":"9mm"}""",
        """{"t":"event","kind":"section","text":"--- Applicant type ---","name":"Applicant type"}""",
        """{"t":"event","kind":"section","text":"--- Applicant ---","name":"Applicant"}""",
        """{"t":"event","kind":"section","text":"--- Responsible person ---","name":"Responsible person"}""",
        """{"t":"event","kind":"section","text":"--- Firearm: details ---","name":"Firearm: details"}""",
        """{"t":"event","kind":"section","text":"--- Trust document ---","name":"Trust document"}""",
        """{"t":"event","kind":"section","text":"--- Read-back check ---","name":"Read-back check"}""",
        """{"t":"event","kind":"section","text":"--- Certify ---","name":"Certify"}""",
        """{"t":"event","kind":"banner","text":"Signed & submitted. In the browser: enter the 6-digit code from your email and click Verify, then enter your eForms PIN and click Submit. Waiting up to 15 min..."}""",
        """{"t":"question","id":1,"kind":"yesno","text":"Sample question: did the example confirmation appear?"}""",
    ];
}
