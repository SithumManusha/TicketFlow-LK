namespace TicketFlow.Application.Abstractions;

/// <summary>
/// Creates and checks the text inside ticket QR codes.
/// The text contains the ticket id plus a signature that only our server can
/// create (it needs a secret key). Anyone can READ a QR code, but nobody can
/// MAKE a valid one for a ticket id they invent, or change the id in a real one.
/// </summary>
public interface IQrSigner
{
    /// <summary>Returns the signed payload for a ticket, e.g. "TF1.{id}.{signature}".</summary>
    string Sign(Guid ticketId);

    /// <summary>True (and the ticket id) only if the payload is well-formed AND its signature is valid.</summary>
    bool TryVerify(string? payload, out Guid ticketId);
}

/// <summary>Turns text into a QR code image.</summary>
public interface IQrCodeRenderer
{
    /// <summary>PNG image bytes of a QR code containing <paramref name="payload"/>.</summary>
    byte[] RenderPng(string payload);
}
