using System.Text.Json;
using NFADesk.Core;
using NFADesk.ViewModels.Settings;
using NFADesk.Views;

namespace NFADesk.Tests;

public sealed class SettingsFormTests
{
    private static SettingsForm Form(string json, bool exists = true, string applicant = "trust", bool template = false)
    {
        var form = new SettingsForm();
        form.Install(new SettingsPayload(exists, JsonSerializer.Deserialize<JSONValue>(json), template, applicant,
            new SettingsOptions
            {
                DefaultDescription = "Example description",
                Questions = [new("11.A", "Question one"), new("11.M.1", "Question two")]
            }));
        return form;
    }

    [Fact]
    public void DefaultsFillOnlyMissingValuesAndKeepUnknownKeys()
    {
        var form = Form("""{"firearm":{"model":"Existing","overall_length":14},"future":{"key":true}}""", exists: false);
        Assert.True(form.Loaded);
        Assert.True(form.Dirty);
        Assert.Equal("trust", form.Text("applicant_type"));
        Assert.Equal("Existing", form.Text("firearm.model"));
        Assert.Equal("14", form.Text("firearm.overall_length"));
        Assert.Equal("Example description", form.Text("firearm.description"));
        Assert.Equal("TRUST", form.Text("files.trust_document_desc"));
        Assert.Equal(JSONValue.Bool(true), form.Settings.At("future.key"));

        form.RestoreFirearmDefaults();
        Assert.Equal("N/A", form.Text("firearm.model"));
        Assert.Equal("12", form.Text("firearm.overall_length"));
        Assert.Equal(JSONValue.Bool(true), form.Settings.At("future.key"));
    }

    [Fact]
    public void DirtyTracksChangesAcceptanceAndSelectedTemplates()
    {
        var form = Form("""
            {"applicant_type":"trust","firearm":{"model":"N/A","overall_length":"12","description":"Example description"},
             "files":{"trust_document_desc":"TRUST"}}
            """);
        Assert.False(form.Dirty);
        form.SetText("trust.name", "Example");
        Assert.True(form.Dirty);
        form.SelectTemplate(0, "template.pdf");
        Assert.Equal("template.pdf", form.NewTemplate);
        form.Accept(true);
        Assert.True(form.Accepted);
        Assert.True(form.Flag("update_check"));
        form.Set("update_check", JSONValue.Bool(false));
        Assert.False(form.Flag("update_check"));
    }

    [Fact]
    public void RemovingAPersonShiftsTheirPdfSelectionsAndKeepsPrimaryPerson()
    {
        var form = Form("{}");
        form.SetPerson(1, SettingsForm.EmptyObject.Set("first_name", JSONValue.String("Robin")), "second.pdf");
        form.SetPerson(2, SettingsForm.EmptyObject.Set("first_name", JSONValue.String("Pat")), "third.pdf");
        form.SetPerson(3, SettingsForm.EmptyObject.Set("first_name", JSONValue.String("Dana")), "fourth.pdf");
        form.RemovePerson(0);
        Assert.Equal(4, form.People.Count);

        form.RemovePerson(2);
        Assert.Equal(3, form.People.Count);
        Assert.Equal("Dana", form.Text("responsible_persons.2.first_name"));
        Assert.Equal("second.pdf", form.Copies["2"]);
        Assert.Equal("fourth.pdf", form.Copies["3"]);
        Assert.False(form.Copies.ContainsKey("4"));
        Assert.Empty(form.Person(0).Properties);
    }

    [Fact]
    public void CleoRequiresTheSavedAtfFileForEachPerson()
    {
        using var root = new TestDirectory();
        Directory.CreateDirectory(root.Join("forms"));
        var form = Form("""{"responsible_persons":[{},{"template":"second.pdf"}]}""", template: true);
        Assert.False(form.HasSavedAtfTemplate(0, root.Path));
        Assert.False(form.HasSavedAtfTemplate(1, root.Path));

        File.WriteAllText(root.Join("forms", "5320.23.pdf"), "");
        File.WriteAllText(root.Join("forms", "second.pdf"), "");
        Assert.True(form.HasSavedAtfTemplate(0, root.Path));
        Assert.True(form.HasSavedAtfTemplate(1, root.Path));

        form.SelectTemplate(0, "replacement.pdf");
        form.SelectTemplate(1, "replacement-second.pdf");
        Assert.False(form.HasSavedAtfTemplate(0, root.Path));
        Assert.False(form.HasSavedAtfTemplate(1, root.Path));
    }

    [Fact]
    public void CleoCannotUseTheSavedPersonNumberAfterAnUnsavedRemoval()
    {
        using var root = new TestDirectory();
        Directory.CreateDirectory(root.Join("forms"));
        File.WriteAllText(root.Join("forms", "second.pdf"), "");
        File.WriteAllText(root.Join("forms", "third.pdf"), "");
        var form = Form("""{"responsible_persons":[{},{"template":"second.pdf"},{"template":"third.pdf"}]}""");
        Assert.True(form.HasSavedAtfTemplate(1, root.Path));
        Assert.True(form.HasSavedAtfTemplate(2, root.Path));

        form.RemovePerson(1);
        Assert.False(form.HasSavedAtfTemplate(1, root.Path));
    }

    [Fact]
    public void SetupDraftPreservesSelectionsAndCopiesAreIndependent()
    {
        var original = Form("{}", exists: false);
        original.SetText("trust.name", "Example");
        original.SelectTemplate(0, "template.pdf");
        original.AddPerson();
        original.SelectTemplate(1, "example.pdf");
        original.Accept(true);

        var draft = new SetupDraft();
        original.Stash(draft);
        original.SelectTemplate(1, "replacement.pdf");

        var restored = Form("{}", exists: false);
        restored.Restore(draft);
        Assert.True(restored.Accepted);
        Assert.Equal(2, restored.People.Count);
        Assert.Equal("Example", restored.Text("trust.name"));
        Assert.Equal("template.pdf", restored.NewTemplate);
        Assert.Equal("example.pdf", restored.Copies["2"]);
        restored.SelectTemplate(1, "");
        Assert.Equal("example.pdf", draft.Copies["2"]);
    }

    [Fact]
    public void EligibilityUsesLiteralDottedKeysAndChecksEveryRelevantPerson()
    {
        var form = Form("""{"applicant_type":"trust","responsible_persons":[{},{}]}""");
        Assert.False(form.EligibilityComplete);
        Assert.False(form.EligibilityYes);
        form.Answer("responsible_persons.0.answers", "11.A", "No");
        form.Answer("responsible_persons.0.answers", "11.M.1", "No");
        Assert.False(form.EligibilityComplete);
        form.Answer("responsible_persons.1.answers", "11.A", "No");
        form.Answer("responsible_persons.1.answers", "11.M.1", "Yes");
        Assert.True(form.EligibilityYes);
        Assert.False(form.EligibilityComplete);
        Assert.True(form.Person(1).At("answers")?.Properties.ContainsKey("11.M.1"));
        form.Answer("responsible_persons.1.answers", "11.M.1", "No");
        Assert.True(form.EligibilityComplete);

        form.SetText("applicant_type", "individual");
        Assert.False(form.EligibilityComplete);
        form.Answer("individual.answers", "11.A", "No");
        form.Answer("individual.answers", "11.M.1", "No");
        Assert.True(form.EligibilityComplete);
    }

    [Fact]
    public void RaceEditsRoundTripSingleAndMultipleEncodingsAndPreserveUnknownChoices()
    {
        var person = SettingsForm.EmptyObject.Set("race", JSONValue.String("Existing value"));
        person = SettingsForm.SetRace(person, "New value", true);
        Assert.Equal(["Existing value", "New value"], SettingsForm.Races(person.At("race")));
        person = SettingsForm.SetRace(person, "New value", false);
        Assert.Equal("Existing value", person.At("race")?.Text);
        person = SettingsForm.SetRace(person, "Existing value", false);
        Assert.Equal(JsonValueKind.Array, person.At("race")?.Element.ValueKind);
        Assert.Empty(SettingsForm.Races(person.At("race")));
    }

    [Theory]
    [InlineData("", true)]
    [InlineData(" Usa ", true)]
    [InlineData("UNITED STATES OF AMERICA", true)]
    [InlineData("Canada", false)]
    public void BirthModeRecognizesSavedCountryAndClearsPreviousState(string country, bool us)
    {
        var person = SettingsForm.EmptyObject.Set("place_of_birth.country", JSONValue.String(country))
            .Set("place_of_birth.state", JSONValue.String("NY"));
        Assert.Equal(us, SettingsForm.BornInUs(person));
        person = SettingsForm.SetBirthMode(person, !us);
        Assert.Equal("", person.At("place_of_birth.state")?.Text);
        Assert.Equal(us ? "" : "United States of America", person.At("place_of_birth.country")?.Text);
    }

    [Fact]
    public void FileRevealResolvesWorkspaceRelativeAndHomePaths()
    {
        using var root = new TestDirectory();
        var path = Path.Combine("forms", "example.pdf");
        Assert.Equal(root.Join(path), SettingsFields.ResolvePath(path, root.Join()));
        Assert.Equal(root.Join(path), SettingsFields.ResolvePath(root.Join(path), root.Join("another")));
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path),
            SettingsFields.ResolvePath("~/forms/example.pdf", root.Join()));
    }

    [Fact]
    public void PhoneQrValidatesSizeAndRows()
    {
        var rows = Enumerable.Repeat(new string('0', 21), 21).ToArray();
        rows[0] = "1" + rows[0][1..];
        var qr = PhoneQr.Parse(string.Join('/', rows));
        Assert.NotNull(qr);
        Assert.Equal(21, qr.Size);
        Assert.True(qr.IsDark(0, 0));
        Assert.False(qr.IsDark(0, 1));
        Assert.Null(PhoneQr.Parse(string.Join('/', rows.Take(20))));
        rows[0] = "x" + rows[0][1..];
        Assert.Null(PhoneQr.Parse(string.Join('/', rows)));
    }
}
