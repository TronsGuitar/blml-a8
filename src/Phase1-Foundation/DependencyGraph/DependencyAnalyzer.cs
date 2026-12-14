using System.Text.RegularExpressions;
using BLML.Phase1Foundation.ProjectModel; // Ensure this namespace is available

namespace BLML.Phase1Foundation.DependencyGraph
{
    public class DependencyAnalyzer
    {
        public class DependencyNode
        {
            public string Name { get; set; }
            public string FilePath { get; set; }
            public ComponentType Type { get; set; }
            // Identify dependencies
            public HashSet<string> References { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public List<string> DependsOn { get; } = new List<string>();
        }

        public enum ComponentType
        {
            Form,
            Module,
            Class,
            UserControl,
            Reference
        }

        /* TODO: Implementation Logic
         * 1. Build a Directed Acyclic Graph (DAG) of project components.
         * 2. Track cross-module calls and global variable usage.
         * 3. Identify circular dependencies that may need refactoring for C#.
         * 4. Determine the optimal order for conversion and compilation.
         * 5. Visualize the dependency graph (optional).
         */

        public Dictionary<string, DependencyNode> BuildDependencyGraph(VB6Project project)
        {
            return BuildDependencyGraph(project, null);
        }

        /// <summary>
        /// Builds the component graph for <paramref name="project"/>. When
        /// <paramref name="projectDirectory"/> is given (the folder holding the .vbp file),
        /// each form, module, class and user control is read from disk and its
        /// <see cref="DependencyNode.DependsOn"/> list is filled with the other components it uses.
        /// </summary>
        public Dictionary<string, DependencyNode> BuildDependencyGraph(VB6Project project, string? projectDirectory)
        {
            var nodes = new Dictionary<string, DependencyNode>(StringComparer.OrdinalIgnoreCase);

            // Add Forms, Modules, Classes to the graph
            foreach (var form in project.Forms)
            {
                var node = CreateNode(form, ComponentType.Form);
                nodes[node.Name] = node;
            }
            foreach (var module in project.Modules)
            {
                var node = CreateNode(module, ComponentType.Module);
                nodes[node.Name] = node;
            }
            foreach (var cls in project.Classes)
            {
                var node = CreateNode(cls, ComponentType.Class);
                nodes[node.Name] = node;
            }
            foreach (var ctl in project.UserControls)
            {
                var node = CreateNode(ctl, ComponentType.UserControl);
                nodes[node.Name] = node;
            }

            // Add References
            foreach (var refLib in project.References)
            {
                var node = new DependencyNode
                {
                    Name = refLib.Description ?? refLib.Guid,
                    Type = ComponentType.Reference,
                    FilePath = refLib.Path
                };
                if (!nodes.ContainsKey(node.Name))
                    nodes[node.Name] = node;
            }

            if (!string.IsNullOrWhiteSpace(projectDirectory))
            {
                PopulateDependsOn(nodes, projectDirectory);
            }

            return nodes;
        }

        private sealed class ComponentSource
        {
            public DependencyNode Node { get; init; } = null!;
            public string VbName { get; init; } = "";
            public List<string> DesignerLines { get; } = new List<string>();
            public List<string> CodeLines { get; } = new List<string>();
        }

        private static readonly Regex VbNameAttribute = new Regex(@"^\s*Attribute\s+VB_Name\s*=\s*""([^""]+)""", RegexOptions.IgnoreCase);
        private static readonly Regex DesignerControl = new Regex(@"^\s*Begin\s+\w+\.(\w+)\s", RegexOptions.IgnoreCase);
        private static readonly Regex ProcedureStart = new Regex(@"^(?:(Public|Private|Friend|Global)\s+)?(?:Static\s+)?(?:Sub|Function|Property\s+(?:Get|Let|Set))\s+(\w+)", RegexOptions.IgnoreCase);
        private static readonly Regex ProcedureEnd = new Regex(@"^End\s+(?:Sub|Function|Property)\b", RegexOptions.IgnoreCase);
        private static readonly Regex DeclareStatement = new Regex(@"^(?:(Public|Private)\s+)?Declare\s+(?:PtrSafe\s+)?(?:Sub|Function)\s+(\w+)", RegexOptions.IgnoreCase);
        private static readonly Regex EnumStart = new Regex(@"^(?:(Public|Private)\s+)?Enum\s+(\w+)", RegexOptions.IgnoreCase);
        private static readonly Regex TypeStart = new Regex(@"^(?:(Public|Private)\s+)?Type\s+(\w+)", RegexOptions.IgnoreCase);
        private static readonly Regex BlockEnd = new Regex(@"^End\s+(?:Enum|Type)\b", RegexOptions.IgnoreCase);
        private static readonly Regex ConstStatement = new Regex(@"^(?:(Public|Private|Global)\s+)?Const\s+(.+)$", RegexOptions.IgnoreCase);
        private static readonly Regex VariableStatement = new Regex(@"^(Public|Global)\s+(?!Event\b|Implements\b)(.+)$", RegexOptions.IgnoreCase);
        private static readonly Regex LeadingName = new Regex(@"^\s*(?:WithEvents\s+)?(\w+)", RegexOptions.IgnoreCase);
        private static readonly Regex NumericLiteral = new Regex(@"&[HhOo][0-9A-Fa-f]+&?|\b\d[\w.]*", RegexOptions.None);
        private static readonly Regex Identifier = new Regex(@"[\p{L}_]\w*", RegexOptions.None);

        /// <summary>
        /// Fills DependsOn by scanning component sources. Component A depends on B when A's
        /// code names B (e.g. "New CFoo", "As CFoo", "frmMain.Show", "Implements CFoo", or a
        /// user control placed on a form) or uses a public member declared in module B
        /// (Sub/Function/Property/Declare/Const/variable/Enum/Type, plus public Enum names and
        /// members of any component). This is token based: string literals, comments and
        /// member accesses (".Name", "!Name") are ignored, and local variables that shadow a
        /// public name are not resolved, so the result can over-approximate.
        /// </summary>
        private static void PopulateDependsOn(Dictionary<string, DependencyNode> nodes, string projectDirectory)
        {
            var sources = new List<ComponentSource>();
            foreach (var node in nodes.Values)
            {
                if (node.Type == ComponentType.Reference || string.IsNullOrWhiteSpace(node.FilePath))
                    continue;

                var relativePath = node.FilePath.Replace('\\', System.IO.Path.DirectorySeparatorChar);
                var fullPath = System.IO.Path.Combine(projectDirectory, relativePath);
                if (!System.IO.File.Exists(fullPath))
                    continue;

                sources.Add(ReadComponent(node, System.IO.File.ReadAllLines(fullPath)));
            }

            // Globally visible name -> components that provide it.
            var providers = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            void AddProvider(string name, string owner)
            {
                if (!providers.TryGetValue(name, out var owners))
                {
                    owners = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    providers[name] = owners;
                }
                owners.Add(owner);
            }

            foreach (var source in sources)
            {
                AddProvider(source.VbName, source.Node.Name);
                foreach (var member in CollectPublicMembers(source.CodeLines, source.Node.Type == ComponentType.Module))
                {
                    AddProvider(member, source.Node.Name);
                }
            }

            foreach (var source in sources)
            {
                var used = new List<string>();
                foreach (var line in source.DesignerLines)
                {
                    var match = DesignerControl.Match(line);
                    if (match.Success)
                        used.Add(match.Groups[1].Value);
                }
                foreach (var line in source.CodeLines)
                {
                    used.AddRange(ReferencedIdentifiers(line));
                }

                foreach (var name in used)
                {
                    if (!providers.TryGetValue(name, out var owners))
                        continue;
                    foreach (var owner in owners)
                    {
                        if (owner.Equals(source.Node.Name, StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (!source.Node.DependsOn.Contains(owner, StringComparer.OrdinalIgnoreCase))
                            source.Node.DependsOn.Add(owner);
                    }
                }
            }
        }

        private static ComponentSource ReadComponent(DependencyNode node, string[] rawLines)
        {
            // .frm/.ctl/.cls files start with a designer/header block that ends at the
            // "Attribute VB_Name" line; .bas files start with that line.
            int nameLine = Array.FindIndex(rawLines, l => VbNameAttribute.IsMatch(l));
            var vbName = nameLine >= 0 ? VbNameAttribute.Match(rawLines[nameLine]).Groups[1].Value : node.Name;
            var source = new ComponentSource { Node = node, VbName = vbName };

            for (int i = 0; i < nameLine; i++)
            {
                source.DesignerLines.Add(rawLines[i]);
            }

            var logical = new System.Text.StringBuilder();
            for (int i = nameLine + 1; i < rawLines.Length; i++)
            {
                var line = StripStringsAndComment(rawLines[i]);
                // Join " _" line continuations into one logical line.
                if (line.EndsWith(" _") || line == "_")
                {
                    logical.Append(line, 0, line.Length - 1).Append(' ');
                    continue;
                }
                logical.Append(line);
                AddStatements(source.CodeLines, logical.ToString());
                logical.Clear();
            }
            if (logical.Length > 0)
                AddStatements(source.CodeLines, logical.ToString());

            return source;
        }

        /// <summary>
        /// Adds each ":"-separated statement of a logical line on its own, so that
        /// "Public a As Long: Public b As Long" yields both declarations. String contents and
        /// comments are already stripped; ":=" (named arguments) is not a separator.
        /// </summary>
        private static void AddStatements(List<string> codeLines, string logicalLine)
        {
            int start = 0;
            for (int i = 0; i <= logicalLine.Length; i++)
            {
                if (i < logicalLine.Length && (logicalLine[i] != ':' || (i + 1 < logicalLine.Length && logicalLine[i + 1] == '=')))
                    continue;
                var statement = logicalLine.Substring(start, i - start).Trim();
                start = i + 1;
                if (statement.Length == 0 || statement.StartsWith("Attribute ", StringComparison.OrdinalIgnoreCase))
                    continue;
                codeLines.Add(statement);
            }
        }

        /// <summary>Replaces string literal contents with spaces and drops ' / Rem comments.</summary>
        private static string StripStringsAndComment(string line)
        {
            var result = new System.Text.StringBuilder(line.Length);
            bool inString = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (inString)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"')
                        {
                            result.Append("  ");
                            i++;
                            continue;
                        }
                        inString = false;
                        result.Append('"');
                    }
                    else
                    {
                        result.Append(' ');
                    }
                    continue;
                }
                if (c == '"')
                {
                    inString = true;
                    result.Append('"');
                    continue;
                }
                if (c == '\'')
                    break;
                if ((c == 'R' || c == 'r') && IsRemStatement(line, i, result))
                    break;
                result.Append(c);
            }
            return result.ToString().TrimEnd();
        }

        private static bool IsRemStatement(string line, int index, System.Text.StringBuilder before)
        {
            if (index + 3 > line.Length || string.Compare(line, index, "Rem", 0, 3, StringComparison.OrdinalIgnoreCase) != 0)
                return false;
            if (index + 3 < line.Length && !char.IsWhiteSpace(line[index + 3]))
                return false;
            // Rem only starts a comment at the beginning of a statement.
            var prefix = before.ToString().TrimEnd();
            return prefix.Length == 0 || prefix.EndsWith(":");
        }

        private static IEnumerable<string> CollectPublicMembers(List<string> codeLines, bool isStandardModule)
        {
            bool inProcedure = false;
            bool inEnum = false;
            bool inType = false;
            bool blockIsPublic = false;

            foreach (var line in codeLines)
            {
                if (inProcedure)
                {
                    if (ProcedureEnd.IsMatch(line))
                        inProcedure = false;
                    continue;
                }
                if (inEnum || inType)
                {
                    if (BlockEnd.IsMatch(line))
                    {
                        inEnum = inType = false;
                        continue;
                    }
                    // Enum members are visible project-wide; Type fields are not.
                    if (inEnum && blockIsPublic)
                    {
                        var member = LeadingName.Match(line);
                        if (member.Success)
                            yield return member.Groups[1].Value;
                    }
                    continue;
                }

                Match match;
                if ((match = DeclareStatement.Match(line)).Success)
                {
                    if (isStandardModule && !IsPrivate(match.Groups[1].Value))
                        yield return match.Groups[2].Value;
                    continue;
                }
                if ((match = EnumStart.Match(line)).Success)
                {
                    inEnum = true;
                    blockIsPublic = !IsPrivate(match.Groups[1].Value);
                    if (blockIsPublic)
                        yield return match.Groups[2].Value;
                    continue;
                }
                if ((match = TypeStart.Match(line)).Success)
                {
                    inType = true;
                    blockIsPublic = !IsPrivate(match.Groups[1].Value);
                    if (blockIsPublic && isStandardModule)
                        yield return match.Groups[2].Value;
                    continue;
                }
                if ((match = ProcedureStart.Match(line)).Success)
                {
                    inProcedure = true;
                    var modifier = match.Groups[1].Value;
                    if (isStandardModule && !IsPrivate(modifier) && !modifier.Equals("Friend", StringComparison.OrdinalIgnoreCase))
                        yield return match.Groups[2].Value;
                    continue;
                }
                if (!isStandardModule)
                    continue;
                if ((match = ConstStatement.Match(line)).Success)
                {
                    // Module-level Const without Public/Global is private.
                    var modifier = match.Groups[1].Value;
                    if (modifier.Equals("Public", StringComparison.OrdinalIgnoreCase) || modifier.Equals("Global", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var name in DeclaredNames(match.Groups[2].Value))
                            yield return name;
                    }
                    continue;
                }
                if ((match = VariableStatement.Match(line)).Success)
                {
                    foreach (var name in DeclaredNames(match.Groups[2].Value))
                        yield return name;
                }
            }
        }

        private static bool IsPrivate(string modifier) => modifier.Equals("Private", StringComparison.OrdinalIgnoreCase);

        /// <summary>Returns the declared names of "a As X, b(10) As Y" or "A = 1, B As Long = 2".</summary>
        private static IEnumerable<string> DeclaredNames(string declarators)
        {
            int depth = 0;
            int start = 0;
            for (int i = 0; i <= declarators.Length; i++)
            {
                if (i < declarators.Length)
                {
                    char c = declarators[i];
                    if (c == '(') depth++;
                    else if (c == ')') depth--;
                    if (c != ',' || depth != 0) continue;
                }
                var name = LeadingName.Match(declarators.Substring(start, i - start));
                if (name.Success)
                    yield return name.Groups[1].Value;
                start = i + 1;
            }
        }

        private static IEnumerable<string> ReferencedIdentifiers(string line)
        {
            line = NumericLiteral.Replace(line, m => new string(' ', m.Length));
            foreach (Match match in Identifier.Matches(line))
            {
                int previous = match.Index - 1;
                while (previous >= 0 && line[previous] == ' ')
                    previous--;
                // Skip member accesses (obj.Name, .Name inside With, rs!Field).
                if (previous >= 0 && (line[previous] == '.' || line[previous] == '!'))
                    continue;
                yield return match.Value;
            }
        }

        private DependencyNode CreateNode(string entry, ComponentType type)
        {
            // entry is typically the file path relative to the project, e.g., "Module1.bas"
            string name = System.IO.Path.GetFileNameWithoutExtension(entry);
            return new DependencyNode
            {
                Name = name,
                FilePath = entry,
                Type = type
            };
        }

        /// <summary>
        /// Returns the components in build/conversion order: every component comes after the
        /// components in its DependsOn list. Returns an empty list when the graph has a cycle.
        /// </summary>
        public List<string> Metadata_GetTopologicalSort(Dictionary<string, DependencyNode> graph)
        {
            // Topological sort using Kahn's algorithm; inDegree counts unsorted dependencies.
            var sorted = new List<string>();
            var inDegree = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var dependents = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var node in graph.Values)
            {
                inDegree[node.Name] = 0;
                dependents[node.Name] = new List<string>();
            }
            foreach (var node in graph.Values)
            {
                foreach (var dep in node.DependsOn.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (dependents.ContainsKey(dep))
                    {
                        inDegree[node.Name]++;
                        dependents[dep].Add(node.Name);
                    }
                }
            }
            var queue = new Queue<string>(inDegree.Where(kv => kv.Value == 0).Select(kv => kv.Key));
            while (queue.Count > 0)
            {
                var name = queue.Dequeue();
                sorted.Add(name);
                foreach (var dependent in dependents[name])
                {
                    inDegree[dependent]--;
                    if (inDegree[dependent] == 0)
                        queue.Enqueue(dependent);
                }
            }
            // If not all nodes are sorted, there is a cycle
            if (sorted.Count != graph.Count)
                return new List<string>(); // Cycle detected
            return sorted;
        }

        public List<string> DetectCircularDependencies(Dictionary<string, DependencyNode> graph)
        {
            // Detect cycles using DFS
            var cycles = new List<string>();
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var stack = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Visit(string node)
            {
                if (stack.Contains(node))
                {
                    cycles.Add(node);
                    return;
                }
                if (visited.Contains(node)) return;
                visited.Add(node);
                stack.Add(node);
                foreach (var dep in graph[node].DependsOn)
                {
                    if (graph.ContainsKey(dep))
                        Visit(dep);
                }
                stack.Remove(node);
            }
            foreach (var node in graph.Keys)
            {
                Visit(node);
            }
            return cycles.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
}
