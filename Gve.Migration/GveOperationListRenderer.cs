using Gve.Text;
using Proteus.Core.Text;
using Proteus.Rendering;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace Gve.Migration;

/// <summary>
/// Renderer for the list of operations executed on a base text. This produces
/// a TEI <c>listChange</c> element with a <c>change</c> child for each
/// operation, having the operation's type in <c>@type</c>, and its text in
/// a <c>code</c> child. The elements representing the effects of operations
/// in the text refer to them via their <c>@source</c> attribute.
/// <para>In a TEI document, the list should be placed in the header, under
/// <c>profileDesc/creation</c>.</para>
/// </summary>
public sealed class GveOperationListRenderer
{
    /// <summary>
    /// The default prefix for the XML IDs of operations.
    /// </summary>
    public const string DEFAULT_ID_PREFIX = "op-";

    /// <summary>
    /// Gets or sets the prefix added to the ID of an operation to build its
    /// XML ID. A prefix is required because the IDs of operations can start
    /// with a digit, which is not allowed in XML.
    /// </summary>
    public string OperationIdPrefix { get; set; } = DEFAULT_ID_PREFIX;

    /// <summary>
    /// Gets or sets a value indicating whether to include the text of each
    /// operation, which also has all its features.
    /// </summary>
    public bool IncludeCode { get; set; } = true;

    /// <summary>
    /// Gets the XML ID for the specified operation ID.
    /// </summary>
    /// <param name="operationId">The operation ID.</param>
    /// <param name="prefix">The prefix.</param>
    /// <returns>XML ID. Any character not allowed in it is escaped.</returns>
    /// <exception cref="ArgumentNullException">operationId</exception>
    public static string GetXmlId(string operationId,
        string? prefix = DEFAULT_ID_PREFIX)
    {
        ArgumentNullException.ThrowIfNull(operationId);
        return XmlConvert.EncodeLocalName(prefix + operationId)!;
    }

    private static string GetTypeName(OperationType type)
    {
        string name = type.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    /// <summary>
    /// Renders the specified operations.
    /// </summary>
    /// <param name="operations">The operations in their order.</param>
    /// <param name="context">The optional context. This is required to render
    /// the features of operations.</param>
    /// <returns>The <c>listChange</c> element, or null when there are no
    /// operations, as this element cannot be empty.</returns>
    /// <exception cref="ArgumentNullException">operations</exception>
    public XElement? Render(IEnumerable<CharChainOperation> operations,
        GveRendererContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(operations);

        GveFeatureMapper mapper = new(context ?? new GveRendererContext());
        List<XElement> changes = [];
        foreach (CharChainOperation operation in operations)
        {
            XElement change = new(NamespaceOptions.TEI + "change",
                new XAttribute(XNamespace.Xml + "id",
                    GetXmlId(operation.Id, OperationIdPrefix)),
                new XAttribute("type", GetTypeName(operation.Type)));
            if (IncludeCode)
            {
                change.Add(new XElement(NamespaceOptions.TEI + "code",
                    new XAttribute("lang", "gve"),
                    operation.ToString()));
            }
            mapper.ApplyOperation(change, operation);
            changes.Add(change);
        }

        return changes.Count == 0 ? null : new XElement(
            NamespaceOptions.TEI + "listChange",
            new XAttribute("ordered", "true"),
            changes.Select(c => new object[] { "\n", c }),
            "\n");
    }
}
