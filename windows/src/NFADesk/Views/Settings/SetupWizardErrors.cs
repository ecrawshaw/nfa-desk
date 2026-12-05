using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using FluentAvalonia.UI.Controls;
using NFADesk.Core;
using static NFADesk.Views.SettingsFields;

namespace NFADesk.Views;

public sealed partial class SetupWizardView
{
    private sealed record StepProblem(string Message, string? Key = null, int? Person = null, SetupStep? Destination = null);

    // The helper returns human-readable strings. Match their field labels before the message body.
    private static readonly Dictionary<string, string> PersonErrorFields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["title"] = "title", ["first name"] = "first_name", ["last name"] = "last_name", ["suffix"] = "suffix",
        ["date of birth"] = "dob", ["sex"] = "sex", ["race/ethnicity"] = "race",
        ["state of birth"] = "place_of_birth.state", ["country of birth"] = "place_of_birth.country",
        ["state of residence"] = "home_address.state", ["home street"] = "home_address.street",
        ["home zip"] = "home_address.zip", ["home city"] = "home_address.city",
        ["fingerprint file"] = "eft", ["eft"] = "eft", ["photo"] = "photo"
    };

    private static readonly Dictionary<string, string> ErrorFields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Trust name"] = "trust.name", ["5320.23 template"] = "template.0",
        ["Trust document"] = "files.trust_document", ["Fingerprint file"] = "files.eft", ["Photo"] = "files.photo",
        ["CLEO agency"] = "cleo.department", ["CLEO official's name"] = "cleo.official", ["CLEO official's title"] = "cleo.title",
        ["CLEO street"] = "cleo.address.street", ["CLEO zip"] = "cleo.address.zip", ["CLEO city"] = "cleo.address.city",
        ["CLEO county"] = "cleo.address.county", ["CLEO state"] = "cleo.address.state",
        ["Model"] = "defaults", ["Default overall length"] = "defaults", ["Description"] = "defaults",
        ["Backup folder"] = "backup_folder"
    };

    private InfoBar? stepError;
    private StepProblem[] displayedProblems = [];

    private InfoBar NewStepError()
    {
        displayedProblems = [];
        stepError = ViewParts.Notice(InfoBarSeverity.Error);
        stepError.Title = "Fix these before you continue";
        return stepError;
    }

    private static StepProblem FieldProblem(string message)
    {
        var label = message.Split(':', 2)[0];
        if (ErrorFields.TryGetValue(label, out var key)) return new(message, key);
        const string supporting = "Supporting document ";
        if (label.StartsWith(supporting, StringComparison.OrdinalIgnoreCase))
        {
            var parts = label[supporting.Length..].Split(' ', 2);
            if (int.TryParse(parts[0], out var document) && document > 0)
                return new(message, $"docs.{document - 1}.{(parts.Length == 1 ? "path" : "description")}");
        }

        const string responsible = "Responsible person ";
        var index = 0;
        if (label.StartsWith(responsible, StringComparison.OrdinalIgnoreCase))
        {
            var number = label[responsible.Length..].Split(' ', '\'')[0];
            if (!int.TryParse(number, out var person) || person < 2) return new(message);
            index = person - 1;
            if (label.EndsWith("'s 5320.23", StringComparison.OrdinalIgnoreCase))
                return new(message, $"template.{index}", index);
        }
        else if (!label.Equals("You", StringComparison.OrdinalIgnoreCase)) return new(message);

        if (label.Length == message.Length) return new(message);
        var fields = message[(label.Length + 1)..].TrimStart().Split(':', 2);
        if (!PersonErrorFields.TryGetValue(fields[0], out var field)) return new(message);
        if (field == "dob")
            message = $"{label}: Enter the date as MM/DD/YYYY, for example 04/15/1980.";
        return new(message, $"responsible_persons.{index}.{field}", index);
    }

    private IEnumerable<StepProblem> ContinueProblems()
    {
        if (Step is >= SetupStep.WhoFiles and <= SetupStep.Options)
        {
            foreach (var message in form.Validation.Errors.Where(message => Target(message) == Step))
                if (Step != SetupStep.Eligibility || !message.StartsWith("Answer questions ", StringComparison.Ordinal))
                    yield return FieldProblem(message);
        }
        if (form.Error is { Length: > 0 } error) yield return new(error);
        switch (Step)
        {
            case SetupStep.Documents:
                var described = form.Validation.Errors.Where(message => Target(message) == Step)
                    .Select(message => FieldProblem(message).Key).ToHashSet();
                foreach (var document in form.Validation.Documents.Where(document => document.Level is not ("ok" or "warn")))
                    if (!described.Contains(document.Key))
                    {
                        var parts = document.Key.Split('.');
                        int? person = parts.Length > 1 && parts[0] is "template" or "responsible_persons" &&
                            int.TryParse(parts[1], out var index)
                            ? index : null;
                        var name = parts[^1] switch
                        {
                            "eft" => "Fingerprint file", "photo" => "Photo", "trust_document" => "Trust document", _ => "5320.23 template"
                        };
                        var who = person is > 0 ? $"Responsible person {person + 1}: " : "";
                        yield return new($"{who}{name}: {document.Detail}", document.Key, person);
                    }
                break;
            case SetupStep.Eligibility:
                foreach (var problem in EligibilityProblems()) yield return problem;
                break;
            case SetupStep.Disclaimer when !form.Accepted && localError is not null:
                yield return new(localError, "disclaimer");
                break;
            case SetupStep.Check when localError is not null:
                var checks = CheckProblems().ToArray();
                if (checks.Length == 0) yield return new(localError, "checks");
                foreach (var problem in checks) yield return problem;
                break;
        }
    }

    private IEnumerable<StepProblem> EligibilityProblems()
    {
        if (form.Options.Questions.Length == 0) yield return new("The helper did not provide the eligibility questions.");
        for (var index = 0; index < (Individual ? 1 : form.People.Count); index++)
        {
            var path = Individual ? "individual.answers" : $"responsible_persons.{index}.answers";
            foreach (var question in form.Options.Questions)
            {
                var answer = form.Answer(path, question.Id);
                var problem = answer switch
                {
                    "No" => null, "Yes" => "A Yes answer stops the helper.", _ => "Choose Yes or No."
                };
                if (problem is not null)
                    yield return new($"{PersonName(index)}, {question.Id}: {problem}", $"{path}.{question.Id}", index);
            }
        }
    }

    private IEnumerable<StepProblem> CheckProblems()
    {
        foreach (var message in form.Validation.Errors.Concat(form.Problems))
            if (!message.StartsWith("Answer questions ", StringComparison.Ordinal))
                yield return RouteCheckProblem(message);
        if (!form.EligibilityComplete)
            foreach (var problem in EligibilityProblems())
                yield return problem with { Destination = SetupStep.Eligibility };
        foreach (var check in model.SetupChecks.Where(check => check.Level == "fail"))
            if (check.Label != "Settings" || form.Exists)
                yield return RouteCheckProblem($"{check.Label}: {check.Detail}");
    }

    private StepProblem RouteCheckProblem(string message)
    {
        var step = Target(message);
        var problem = FieldProblem(message);
        return step == SetupStep.Check ? problem with { Key = "checks" } : problem with { Destination = step };
    }

    private IEnumerable<ErrorField> ErrorFieldsOnPage() =>
        (scroll.Content as Control)?.GetLogicalDescendants().OfType<ErrorField>() ?? [];

    private void ShowContinueErrors()
    {
        if (!Current) return;
        showStepErrors = true;
        UpdateStatus();
        scroll.Offset = default;
    }

    private void UpdateStepErrors()
    {
        if (!showStepErrors || stepError is null) return;
        var problems = ContinueProblems().Distinct().ToArray();
        foreach (var field in ErrorFieldsOnPage())
            field.ShowErrors(problems.Where(problem => problem.Key == field.Key).Select(problem => problem.Message));

        if (displayedProblems.SequenceEqual(problems)) return;
        displayedProblems = problems;
        stepError.IsOpen = problems.Length > 0;
        var links = new StackPanel { Spacing = 2 };
        foreach (var problem in problems)
        {
            var message = Step == SetupStep.Check ? SafeAnswer(problem.Message) : problem.Message;
            if (problem.Key is null && problem.Destination is null)
            {
                links.Children.Add(ViewParts.Text(message));
                continue;
            }
            var button = new HyperlinkButton { Content = ViewParts.Text(message) };
            button.Click += (_, _) => FocusProblem(problem);
            links.Children.Add(button);
        }
        stepError.Content = links;
    }

    private void FocusProblem(StepProblem problem)
    {
        if (problem.Destination is { } destination && destination != Step)
        {
            Navigate(destination);
            if (Step != destination) return;
            showStepErrors = true;
            UpdateStatus();
        }
        if (Step is SetupStep.Documents or SetupStep.Eligibility && problem.Person is { } person && person != PersonIndex)
        {
            selectedPerson = person;
            Render();
        }
        if (ErrorFieldsOnPage().FirstOrDefault(field => field.Key == problem.Key) is not { } target) return;
        if (problem.Destination is not null)
            target.ShowErrors(displayedProblems.Where(item => item.Key == target.Key).Select(item => item.Message)
                .Append(problem.Message).Distinct());
        foreach (var expander in target.GetLogicalAncestors().OfType<Expander>())
            expander.IsExpanded = true;
        Dispatcher.UIThread.Post(() =>
        {
            target.Input.Focus();
            target.BringIntoView();
        }, DispatcherPriority.Loaded);
    }
}
