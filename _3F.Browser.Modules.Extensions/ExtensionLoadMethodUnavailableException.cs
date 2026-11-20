using System;

namespace _3F.Browser.Modules.Extensions;

internal sealed class ExtensionLoadMethodUnavailableException : InvalidOperationException
{
	public ExtensionLoadMethodUnavailableException(string message, Exception innerException)
		: base(message, innerException)
	{
	}
}
