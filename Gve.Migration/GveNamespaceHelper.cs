using Proteus.Core.Text;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Gve.Migration;

/// <summary>
/// Helper for options with prefixed XML names.
/// </summary>
internal static class GveNamespaceHelper
{
    /// <summary>
    /// Checks that all the specified names can be resolved. Otherwise, a name
    /// with an unknown prefix would silently have no namespace.
    /// </summary>
    /// <param name="options">The options.</param>
    /// <param name="names">The names. Null or empty names are ignored.</param>
    /// <exception cref="ArgumentException">invalid name</exception>
    public static void CheckNames(NamespaceOptions options,
        params string?[] names)
    {
        IReadOnlyDictionary<string, string> namespaces = options.Namespaces;

        foreach (string name in names.Where(n => !string.IsNullOrEmpty(n))
            .Select(n => n!))
        {
            int i = name.IndexOf(':');
            if (i > -1 && !namespaces.ContainsKey(name[..i]))
            {
                throw new ArgumentException(
                    $"Unknown namespace prefix in \"{name}\"", nameof(names));
            }
            try
            {
                options.ResolvePrefixedName(name);
            }
            catch (System.Xml.XmlException ex)
            {
                throw new ArgumentException(
                    $"Invalid XML name \"{name}\"", nameof(names), ex);
            }
        }
    }
}
