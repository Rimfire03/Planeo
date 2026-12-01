using Planeo.Core.Models;
using Planeo.Core.Services;
using Xunit;

namespace Planeo.Tests;

public class PlanningTests
{
    [Fact]
    public void NextFollowsRecurrenceFromPlannedDate()
    {
        var d = new DateTime(2026, 1, 31);
        Assert.Equal(new DateTime(2026, 2, 7), PlanningService.Next(Recurrence.Hebdo, d));
        Assert.Equal(new DateTime(2026, 2, 28), PlanningService.Next(Recurrence.Mensuel, d));
        Assert.Equal(new DateTime(2027, 1, 31), PlanningService.Next(Recurrence.Annuel, d));
    }

    [Fact]
    public void WeekStartIsMonday() =>
        Assert.Equal(new DateTime(2026, 12, 7), PlanningService.WeekStart(new DateTime(2026, 12, 13)));
}
