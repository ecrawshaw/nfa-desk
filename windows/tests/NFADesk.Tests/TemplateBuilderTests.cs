using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using NFADesk.Views;
using static NFADesk.Tests.QueueAddTests;

namespace NFADesk.Tests;

public sealed class TemplateBuilderTests
{
    public static bool HasFixtureHelper => QueueAddTests.HasFixtureHelper;

    [Theory(Skip = "Set NFADESK_TEST_HELPER to a helper checkout with its test environment installed.",
        SkipUnless = nameof(HasFixtureHelper))]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BuildsBothCopiesFromTheFormAndSignature(bool signed)
    {
        using var directory = new TestDirectory();
        var token = TestContext.Current.CancellationToken;
        var workspace = await MakeFixtureAsync(directory, empty: false, token);
        await HeadlessTest.RunAsync(async () =>
        {
            var model = CreateModel(directory, workspace);
            var sheet = new TemplateBuilderSheet(model, 0, new Dictionary<string, string> { ["name"] = "JOHN Q DOE" });
            var window = sheet.CreateWindow("Make a 5320.23 template");
            window.Show();
            try
            {
                await UntilAsync(() => window.GetVisualDescendants().OfType<TextBox>().Any(), "the questionnaire");
                Assert.Equal("JOHN Q DOE", Named<TextBox>(window, "Full legal name").Text);
                Assert.Equal("DOE FAMILY TRUST", Named<TextBox>(window, "Trust or entity name").Text);
                var filler = new Dictionary<string, string>
                {
                    ["Street address"] = "100 OAK ST", ["Home street address"] = "100 OAK ST", ["City"] = "SPRINGFIELD",
                    ["State"] = "OH", ["ZIP code"] = "45501"
                };
                foreach (var box in window.GetVisualDescendants().OfType<TextBox>())
                    if (string.IsNullOrEmpty(box.Text) && filler.TryGetValue(Avalonia.Automation.AutomationProperties.GetName(box) ?? "", out var value))
                        box.Text = value;
                Named<TextBox>(window, "Social Security Number (optional; printed on the ATF copy only, never saved)").Text = "000-00-0000";
                foreach (var radio in window.GetVisualDescendants().OfType<RadioButton>())
                    radio.IsChecked = (radio.GroupName, radio.Content) switch
                    {
                        ("tpl-6m2", "N/A") or ("tpl-upin", "No") or ("tpl-us_citizen", "Yes") or ("tpl-ethnicity", "Not Hispanic or Latino") => true,
                        (var g, "No") when g!.StartsWith("tpl-6", StringComparison.Ordinal) && g != "tpl-6m2" => true,
                        _ => radio.IsChecked
                    };
                var pad = window.GetVisualDescendants().OfType<SignaturePad>().Single();
                if (signed) pad.AddStroke(new Point(20, 80), new Point(60, 60), new Point(120, 90), new Point(200, 70));
                Click(GetButton(window, "Make the PDFs"));
                if (!signed)
                {
                    await UntilAsync(() => window.GetVisualDescendants().OfType<SelectableTextBlock>().Any(t => t.Text == "Sign in the box above first."), "the sign-first problem");
                    return;
                }
                await UntilAsync(() => window.GetVisualDescendants().OfType<Button>().Any(b => Equals(b.Content, "Use this template"))
                    || window.GetVisualDescendants().OfType<SelectableTextBlock>().Any(t => t.Foreground == FilingControls.ErrorBrush), "the preview");
                var errors = window.GetVisualDescendants().OfType<SelectableTextBlock>().Where(t => t.Foreground == FilingControls.ErrorBrush).Select(t => t.Text);
                Assert.True(window.GetVisualDescendants().OfType<Button>().Any(b => Equals(b.Content, "Use this template")), string.Join(" | ", errors));
                Click(GetButton(window, "Use this template"));
                Assert.NotNull(sheet.Result);
                Assert.True(File.Exists(sheet.Result!.Atf) && File.Exists(sheet.Result.Cleo));
                Assert.Equal(2, sheet.Result.Previews.Length);
                Assert.DoesNotContain("000-00-0000", string.Join("|", sheet.Result.Previews.Append(sheet.Result.Atf)));
                Assert.Empty(Directory.GetFiles(Path.GetTempPath(), "nfa-desk-signature-*.png"));
            }
            finally { window.Close(); }
        }, token);
    }
}
