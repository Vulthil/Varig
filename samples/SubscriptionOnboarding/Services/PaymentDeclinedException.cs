namespace Onboarding.Services;

/// <summary>The payment provider declined a charge. Another attempt gets the same answer.</summary>
public sealed class PaymentDeclinedException(string message) : Exception(message);
