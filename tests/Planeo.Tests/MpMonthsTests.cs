using Planeo.Core.Models;
using Planeo.Core.Services;
using Xunit;

namespace Planeo.Tests;

public class MpMonthsTests
{
    [Theory]
    [InlineData(30, 12)]
    [InlineData(61, 6)]
    [InlineData(91, 4)]
    [InlineData(122, 3)]
    [InlineData(183, 2)]
    [InlineData(365, 1)]
    public void DaysConvertToTimesPerYear(int days, int times) => Assert.Equal(times, MpMonths.TimesFromDays(days));

    [Theory]
    [InlineData(7)]
    [InlineData(14)]
    [InlineData(730)]
    [InlineData(1092)]
    [InlineData(0)]
    public void OtherFrequenciesStayInDays(int days) => Assert.Null(MpMonths.TimesFromDays(days));

    [Theory]
    [InlineData("1 4 7 10", "1,4,7,10")]
    [InlineData("Jan, avr; JUILLET oct", "1,4,7,10")]
    [InlineData("février, août, décembre", "2,8,12")]
    [InlineData("juin juil", "6,7")]
    public void LooseMonthsAreUnderstood(string text, string expected) =>
        Assert.Equal(expected, string.Join(",", MpMonths.ParseLoose(text)!));

    [Theory]
    [InlineData("13")]
    [InlineData("janv truc")]
    [InlineData("0")]
    public void NonMonthsAreRejected(string text) => Assert.Null(MpMonths.ParseLoose(text));

    [Fact]
    public void FormatParseDisplayRoundTrip()
    {
        Assert.Equal("/1/4/7/10/", MpMonths.Format(new[] { 10, 1, 7, 4, 4 }));
        Assert.Equal(new[] { 1, 4, 7, 10 }, MpMonths.Parse("/1/4/7/10/"));
        Assert.Equal("Jan, Avr", MpMonths.Display("/1/4/"));
    }

    [Fact]
    public void TheoreticalHoursRoundTrip()
    {
        var factory = new DbContextFactory(Path.Combine(Path.GetTempPath(), $"planeo-test-{Guid.NewGuid():N}.db"));
        factory.EnsureDatabaseUpToDate("0.0.0");
        using var db = factory.Create();
        db.MaintenanceTasks.AddRange(new MaintenanceTask { Titre = "A", HeuresTheoriques = 1.5 }, new MaintenanceTask { Titre = "B" });
        db.SaveChanges();
        Assert.Equal(1.5, db.MaintenanceTasks.Single(t => t.Titre == "A").HeuresTheoriques);
        Assert.Null(db.MaintenanceTasks.Single(t => t.Titre == "B").HeuresTheoriques);
    }

    [Fact]
    public void ConvertTradeSpreadsAnnualMpsOverTheLeastLoadedMonths()
    {
        var factory = new DbContextFactory(Path.Combine(Path.GetTempPath(), $"planeo-test-{Guid.NewGuid():N}.db"));
        factory.EnsureDatabaseUpToDate("0.0.0");
        using var db = factory.Create();
        var trade = new Trade { Nom = "CVC" };
        db.Trades.Add(trade);
        db.SaveChanges();
        for (var i = 0; i < 12; i++) db.MaintenanceTasks.Add(new MaintenanceTask { Titre = "A" + i, TradeId = trade.Id, NumeroMp = i + 1, FrequenceJours = 365 });
        db.MaintenanceTasks.Add(new MaintenanceTask { Titre = "H", TradeId = trade.Id, NumeroMp = 99, FrequenceJours = 7 });
        db.SaveChanges();
        Assert.Equal(12, MpMonths.ConvertTrade(db, trade.Id, new DateTime(2026, 3, 1)));
        db.SaveChanges();
        var annual = db.MaintenanceTasks.Where(t => t.NumeroMp < 99).ToList();
        Assert.All(annual, t => Assert.Equal(0, t.FrequenceJours));
        Assert.Equal(12, annual.Select(t => t.Mois).Distinct().Count()); // un mois différent chacune : charge répartie
        var weekly = db.MaintenanceTasks.Single(t => t.NumeroMp == 99);
        Assert.Equal(7, weekly.FrequenceJours);
        Assert.Equal("", weekly.Mois);
    }
}
