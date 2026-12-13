using System.Collections.Generic;
using Kavita.Models.Organizer;

namespace Kavita.API.Services.Organizer;

/// <summary>
/// Kavita-mod: builds a book's folder and file name from its details and a library's naming patterns. Only works
/// out names; never touches a file.
/// </summary>
public interface IBookNamer
{
    /// <exception cref="System.ArgumentException">A pattern is invalid, or a detail the kind of book needs is missing</exception>
    BookName Build(NamingInput input, NamingPatterns? patterns = null);

    /// <summary>
    /// Problems with a pattern, for showing in settings. Empty when it is fine.
    /// </summary>
    IList<string> Validate(string pattern);
}
