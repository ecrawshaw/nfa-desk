using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using NFADesk.Core;
using NFADesk.ViewModels.Settings;
using static NFADesk.Views.SettingsFields;

namespace NFADesk.Views;

public sealed partial class SetupWizardView
{
    [GeneratedRegex(@"(?<![0-9])(?:[0-9]{9}|[0-9]{3}[\s.\p{Pd}]+[0-9]{2}[\s.\p{Pd}]+[0-9]{4})(?![0-9])")]
    private static partial Regex SsnPattern();

    private Control AnswerCards()
    {
        var cards = Stack();
        cards.Children.Add(AnswerCard("Who files", SetupStep.WhoFiles,
            Answer("Applicant", Individual ? "Individual" : "Trust")));
        cards.Children.Add(AnswerCard("You", SetupStep.You,
            [.. PersonAnswers(0), Answer("UPIN", form.Text("individual.upin"))]));
        cards.Children.Add(AnswerCard("Trust", SetupStep.WhoFiles, Individual
            ? [Note("Applies to trust filings.")]
            : [Answer("Trust name", form.Text("trust.name")),
                Answer("Trust document description", form.Text("files.trust_document_desc"))]));

        var others = Stack();
        if (Individual) others.Children.Add(Note("Applies to trust filings."));
        else if (form.People.Count < 2) others.Children.Add(Note("No other people added."));
        else
            for (var index = 1; index < form.People.Count; index++)
                others.Children.Add(Group(SafeAnswer(PersonName(index)), PersonAnswers(index)));
        cards.Children.Add(AnswerCard("Other people", Individual ? SetupStep.WhoFiles : SetupStep.OtherPeople, others));

        cards.Children.Add(AnswerCard("Documents", SetupStep.Documents, DocumentAnswers()));
        cards.Children.Add(AnswerCard("Eligibility", SetupStep.Eligibility, EligibilityAnswers()));
        cards.Children.Add(AnswerCard("CLEO", SetupStep.Cleo,
            Answer("Department", form.Text("cleo.department")), Answer("Official", form.Text("cleo.official")),
            Answer("Title", form.Text("cleo.title")), Answer("Street", form.Text("cleo.address.street")),
            Answer("ZIP", form.Text("cleo.address.zip")), Answer("City", form.Text("cleo.address.city")),
            Answer("County", form.Text("cleo.address.county")),
            Answer("State", SetupInput.State(form.Text("cleo.address.state")))));
        cards.Children.Add(AnswerCard("Options", SetupStep.Options,
            Answer("Put serial in the control number", YesNo(form.Flag("icn_serial"))),
            Answer("Make a CLEO packet after each batch", YesNo(form.Flag("cleo_packet_after_batch"))),
            Answer("Check for new versions", YesNo(form.Flag("update_check"))),
            Answer("Backup folder", form.Text("backup_folder"))));
        return cards;
    }

    private Control AnswerCard(string topic, SetupStep destination, params Control[] answers)
    {
        var change = ViewParts.Button("Change", () => Navigate(destination, changeAnswer: true));
        AutomationProperties.SetName(change, $"Change {topic}");
        return ViewParts.Card(Stack(Trailing(ViewParts.Subtitle(topic), change), new Separator(), Stack(answers)));
    }

    private Control[] PersonAnswers(int index)
    {
        var person = form.Person(index);
        string Read(string path) => person.At(path)?.Text ?? "";
        var us = SettingsForm.BornInUs(person);
        return
        [
            Answer("Title", Read("title")), Answer("First name", Read("first_name")), Answer("Middle name", Read("middle_name")),
            Answer("Last name", Read("last_name")), Answer("Suffix", Read("suffix")), Answer("Email", Read("email")),
            Answer("Date of birth", Read("dob")), Answer("Sex", Read("sex")),
            Answer("Race / ethnicity", string.Join(", ", SettingsForm.Races(person.At("race")))),
            Answer("Born in the US", YesNo(us)), us
                ? Answer("State of birth", SetupInput.State(Read("place_of_birth.state")))
                : Answer("Country of birth", Read("place_of_birth.country")),
            Answer("Home street", Read("home_address.street")), Answer("Home ZIP", Read("home_address.zip")),
            Answer("Home city", Read("home_address.city")), Answer("State of residence", SetupInput.State(Read("home_address.state")))
        ];
    }

    private Control DocumentAnswers()
    {
        var documents = Stack();
        for (var index = 0; index < (Individual ? 1 : form.People.Count); index++)
        {
            var prefix = index == 0 ? "files" : $"responsible_persons.{index}";
            var template = TemplatePath(index);
            var person = Group(SafeAnswer(PersonName(index)),
                DocumentAnswer("5320.23 template", template, $"template.{index}", optional: Individual),
                DocumentAnswer("Photo", form.Text($"{prefix}.photo"), $"{prefix}.photo"),
                DocumentAnswer("Fingerprint file", form.Text($"{prefix}.eft"), $"{prefix}.eft"));
            var cleoName = index == 0 ? "5320.23.cleo.pdf" :
                Path.GetFileNameWithoutExtension(form.Text($"{prefix}.template")) + ".cleo.pdf";
            var cleoPath = workspace is null ? null : Path.Combine(workspace, "forms", cleoName);
            if (form.PendingCleo.TryGetValue(index, out var pending))
                person.Children.Add(DocumentAnswer("5320.23 CLEO copy", pending));
            else if (System.IO.File.Exists(cleoPath))
                person.Children.Add(DocumentAnswer("5320.23 CLEO copy", cleoPath));
            documents.Children.Add(person);
        }
        if (!Individual)
            documents.Children.Add(DocumentAnswer("Trust document", form.Text("files.trust_document"), "files.trust_document"));
        var supporting = form.Settings.At("docs")?.Items ?? [];
        for (var index = 0; index < supporting.Count; index++)
        {
            var key = $"docs.{index}.path";
            documents.Children.Add(DocumentAnswer($"Supporting document {index + 1}", form.Text(key), key));
            documents.Children.Add(Answer("Description", form.Text($"docs.{index}.description")));
        }
        return documents;
    }

    private Control DocumentAnswer(string label, string? path, string? key = null, bool optional = false)
    {
        if (string.IsNullOrWhiteSpace(path)) return Answer(label, optional ? "Not selected" : "⚠ Not selected");
        var result = form.Validation.Documents.FirstOrDefault(document => document.Key == key);
        var okay = result is not null ? result.Level == "ok" : FileFound(path) &&
            (key is null || !form.Validation.Errors.Any(problem => FieldProblem(problem).Key == key));
        var name = Path.GetFileName(path.Replace('\\', '/'));
        return Answer(label, $"{name} {(okay ? "✓" : "⚠")}");
    }

    private bool FileFound(string path)
    {
        try { return System.IO.File.Exists(ResolvePath(path, workspace)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { return false; }
    }

    private Control EligibilityAnswers()
    {
        var people = Stack();
        for (var index = 0; index < (Individual ? 1 : form.People.Count); index++)
        {
            var path = Individual ? "individual.answers" : $"responsible_persons.{index}.answers";
            var answers = Group(SafeAnswer(PersonName(index)));
            foreach (var question in form.Options.Questions)
                answers.Children.Add(Answer(question.Id, form.Answer(path, question.Id)));
            people.Children.Add(answers);
        }
        return people;
    }

    private static string YesNo(bool value) => value ? "Yes" : "No";
    private static string SafeAnswer(string value) => SsnPattern().Replace(value, "[hidden]");

    private static Control Answer(string label, string value)
    {
        var name = ViewParts.BodyStrong(label + ":");
        var answer = ViewParts.Text(string.IsNullOrWhiteSpace(value) ? "Not entered" : SafeAnswer(value));
        answer.Margin = new Thickness(12, 0, 0, 0);
        Grid.SetColumn(answer, 1);
        return new Grid { ColumnDefinitions = new ColumnDefinitions("2*,3*"), Children = { name, answer } };
    }
}
