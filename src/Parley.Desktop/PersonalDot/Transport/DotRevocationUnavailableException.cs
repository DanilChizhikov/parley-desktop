using System.Security.Authentication;

namespace Parley.Desktop.PersonalDot.Transport;

internal sealed class DotRevocationUnavailableException() : AuthenticationException("Certificate revocation status could not be established.");
