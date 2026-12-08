namespace Varig.Tests.Runtime.Fixtures;

internal sealed record TripInput(FailureHandling Handling, int HotelCancelFailures = 0, bool BookingIsFinal = false);
