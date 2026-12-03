using NFADesk.Views;

namespace NFADesk.Tests;

public sealed class CleoCopyRowsTests
{
    [Theory]
    [InlineData(false, "Not set", "Choose…")]
    [InlineData(true, "Set", "Replace…")]
    public void CopyStateShowsTheMatchingAction(bool set, string state, string action)
    {
        var person = new CleoCopyRows.CleoPerson(1, "Your 5320.23", set);
        Assert.Equal(state, person.StateText);
        Assert.Equal(action, person.ChooseText);
    }

    [Theory]
    [InlineData(false, false, "Continue setup to save your settings.")]
    [InlineData(false, true, "Continue setup to save your settings.")]
    [InlineData(true, false, "Choose the ATF copy and continue setup to save it.")]
    public void UnsavedPrerequisitesExplainHowToAddTheCopyLater(bool settingsSaved, bool templateSaved, string instructions)
    {
        Assert.Equal($"{instructions} Then return here or add the CLEO copy in Settings.",
            CleoCopyRows.SetupNote(settingsSaved, templateSaved));
    }

    [Fact]
    public void SavedPrerequisitesNeedNoNote()
    {
        Assert.Null(CleoCopyRows.SetupNote(settingsSaved: true, templateSaved: true));
    }
}
