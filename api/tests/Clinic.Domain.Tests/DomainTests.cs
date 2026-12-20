namespace Clinic.Domain.Tests;

/// <summary>C#-specific checks next to the shared vectors: wire names, parsing, search keys without ICU.</summary>
public sealed class DomainTests
{
    [Theory]
    [InlineData("Zoë Muñoz", "zoe munoz")]
    [InlineData("  ÉLODIE Ångström ", "elodie angstrom")]
    [InlineData("O'Brien", "o'brien")]
    public void SearchKey_strips_accents_and_case(string input, string expected) => Assert.Equal(expected, ClientRules.SearchKey(input));

    [Theory]
    [InlineData("09:30", 570)]
    [InlineData("00:00", 0)]
    [InlineData("23:45", 1425)]
    public void ParseHm_accepts_24h_times(string input, int expected) => Assert.Equal<int?>(expected, ClinicCalendar.ParseHm(input));

    [Theory]
    [InlineData("9:30")]
    [InlineData("24:00")]
    [InlineData("10:60")]
    [InlineData("1030")]
    [InlineData("")]
    public void ParseHm_rejects_anything_else(string input) => Assert.Null(ClinicCalendar.ParseHm(input));

    [Fact]
    public void Status_wire_names_round_trip()
    {
        foreach (var s in Enum.GetValues<AppointmentStatus>()) Assert.Equal(s, AppointmentStatusNames.Parse(s.Wire));
        Assert.Equal("checked_in", AppointmentStatus.CheckedIn.Wire);
        Assert.False(AppointmentStatusNames.TryParse("CheckedIn", out _));
    }

    [Fact]
    public void Phones_normalise_to_ten_digits()
    {
        Assert.Equal("4155550199", ClientRules.NormalizePhone("+1 (415) 555-0199"));
        Assert.Null(ClientRules.NormalizePhone("(415) 555-01"));
        Assert.Equal("(415) 555-0199", ClientRules.FormatPhone("4155550199"));
    }

    [Fact]
    public void Generator_is_deterministic()
    {
        var a = SampleDataGenerator.Generate(new DateOnly(2027, 3, 1), 600);
        var b = SampleDataGenerator.Generate(new DateOnly(2027, 3, 1), 600);
        Assert.Equal(a.Appointments.Select(x => $"{x.Id}{x.Status}{x.Start}"), b.Appointments.Select(x => $"{x.Id}{x.Status}{x.Start}"));
    }
}
