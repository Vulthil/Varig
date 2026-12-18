namespace Varig.Tests.Runtime.Fixtures;

internal sealed record BookingInput(string PaymentKey, bool CatchesCancel = false, int HotelCancelFailures = 0);
