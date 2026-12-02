using System.Text.Json;
using NFADesk.Core;

namespace NFADesk.Tests;

public sealed class JSONValueTests
{
    [Fact]
    public void RoundTripPreservesUnknownValuesAndTypes()
    {
        const string data = """{"unknown":{"flag":true,"nothing":null,"number":123.125,"list":[false,4,"5"]},"cleo":{"address":{"zip":"00123"}}}""";
        var tree = JsonSerializer.Deserialize<JSONValue>(data);
        var unknown = tree.At("unknown");
        tree = tree.Set("cleo.address.zip", JSONValue.String("02134"));
        var decoded = JsonSerializer.Deserialize<JSONValue>(JsonSerializer.Serialize(tree));
        Assert.Equal(unknown, decoded.At("unknown"));
        Assert.Equal(JSONValue.String("02134"), decoded.At("cleo.address.zip"));
        Assert.Equal(JSONValue.Bool(true), decoded.At("unknown.flag"));
        Assert.Equal(JSONValue.Number(123.125m), decoded.At("unknown.number"));
        Assert.Equal(JSONValue.Null, decoded.At("unknown.nothing"));
    }

    [Fact]
    public void CreatesNestedObjectsAndArraysWithoutLosingSiblings()
    {
        var tree = JSONValue.Object(new Dictionary<string, JSONValue> { ["extension"] = JSONValue.Bool(true) })
            .Set("responsible_persons.0.dob", JSONValue.String("01/02/1990"))
            .Set("responsible_persons.0.home_address.state", JSONValue.String("Texas"))
            .Set("responsible_persons.2.first_name", JSONValue.String("Jane"));
        Assert.Equal(JSONValue.String("01/02/1990"), tree.At("responsible_persons.0.dob"));
        Assert.Equal(JSONValue.String("Texas"), tree.At("responsible_persons.0.home_address.state"));
        Assert.Equal(JSONValue.Null, tree.At("responsible_persons.1"));
        Assert.Equal(JSONValue.String("Jane"), tree.At("responsible_persons.2.first_name"));
        Assert.Equal(JSONValue.Bool(true), tree.At("extension"));
    }

    [Fact]
    public void MissingAndInvalidArrayReadsAndWrites()
    {
        var tree = JSONValue.Null.Set("0.name", JSONValue.String("A"));
        Assert.Null(tree.At("9.name"));
        Assert.Null(tree.At("-1"));
        Assert.Null(tree.At("name"));
        Assert.Null(tree.At("0.name.child"));
        Assert.Equal(tree, tree.Set("bad.path", JSONValue.String("invalid")));
        Assert.Equal(tree, tree.Set("-1.name", JSONValue.String("invalid")));
        Assert.Equal(JSONValue.String("B"), tree.Set("0.name", JSONValue.String("B")).At("0.name"));
    }

    [Fact]
    public void LiteralDottedAndNumericObjectKeys()
    {
        var tree = JsonSerializer.Deserialize<JSONValue>("""{"copies":{}}""")
            .Set(["individual", "answers", "11.M.1"], JSONValue.String("No"))
            .Set("copies.2", JSONValue.String("signed.pdf"));
        Assert.Equal(JSONValue.String("No"), tree.At(["individual", "answers", "11.M.1"]));
        Assert.Equal(JsonSerializer.Deserialize<JSONValue>("""{"2":"signed.pdf"}"""), tree.At("copies"));
        Assert.Null(tree.At("individual.answers.11.M.1"));
    }

    [Fact]
    public void EmptyPathAndEngineTransport()
    {
        var tree = JSONValue.Null.Set(ReadOnlySpan<string>.Empty, JSONValue.Null.Set("key", JSONValue.String("value")));
        Assert.Equal(tree, tree.At(""));
        Assert.Equal("value", tree.Element.GetProperty("key").GetString());
        Assert.Equal("""{"settings":{"key":"value"}}""", Protocol.Json(new { Settings = tree }));
    }
}
