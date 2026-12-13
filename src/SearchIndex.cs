using Microsoft.Data.Sqlite;
using System.Text.RegularExpressions;

namespace Shiju;

/// <summary>Rebuildable local full-text index. The note files remain the source of truth.</summary>
internal sealed class SearchIndex : IDisposable
{
    private readonly string _dbFile;
    private readonly Dictionary<string, Note> _notes = new(StringComparer.Ordinal);
    private SqliteConnection? _connection;
    private bool _disposed;

    public SearchIndex(string dbFile) => _dbFile = dbFile==":memory:" ? dbFile : Path.GetFullPath(dbFile);

    public bool Indexed { get; private set; }

    /// <summary>Rebuild the FTS index from the authoritative note snapshot.</summary>
    public void Rebuild(IEnumerable<Note> notes)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _notes.Clear();
        foreach (var note in notes)
            if (!note.Deleted && !string.IsNullOrWhiteSpace(note.Id)) _notes[note.Id] = note;

        Indexed = false;
        try
        {
            EnsureConnection();
            using var transaction = _connection!.BeginTransaction();
            Execute("DROP TABLE IF EXISTS note_search;", transaction);
            Execute("CREATE VIRTUAL TABLE note_search USING fts5(id UNINDEXED, body, tokenize='trigram');", transaction);
            foreach (var note in _notes.Values) Insert(note, transaction);
            transaction.Commit();
            Indexed = true;
        }
        catch
        {
            Indexed = false;
            CloseConnection();
        }
    }

    /// <summary>Update one note in the memory snapshot and, when available, in FTS.</summary>
    public void Upsert(Note n)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(n.Id)) return;

        if (n.Deleted)
        {
            _notes.Remove(n.Id);
            if (Indexed) TryUpdateFts(n, deleteOnly: true);
            return;
        }

        _notes[n.Id] = n;
        if (Indexed) TryUpdateFts(n, deleteOnly: false);
    }

    public HashSet<string> Find(string query)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var terms = SplitTerms(query);
        if (terms.Length == 0) return new HashSet<string>(StringComparer.Ordinal);

        // Trigram MATCH handles arbitrary Chinese substrings for terms of 3+ characters.
        // Short terms remain in the final in-memory filter, since trigram has no short token.
        var longTerms = terms.Where(t => t.Length >= 3).ToArray();
        if (Indexed && longTerms.Length > 0)
        {
            try
            {
                using var command = _connection!.CreateCommand();
                command.CommandText = "SELECT id FROM note_search WHERE body MATCH $match";
                command.Parameters.AddWithValue("$match", string.Join(" AND ", longTerms.Select(QuoteFtsTerm)));
                var candidates = new HashSet<string>(StringComparer.Ordinal);
                using var reader = command.ExecuteReader();
                while (reader.Read()) candidates.Add(reader.GetString(0));
                return candidates.Where(id => _notes.TryGetValue(id, out var n) && Matches(n, terms))
                    .ToHashSet(StringComparer.Ordinal);
            }
            catch
            {
                Indexed = false;
                CloseConnection();
            }
        }

        return _notes.Values.Where(n => Matches(n, terms)).Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
    }

    public List<(Note Item, string Reason)> Related(Note note, IEnumerable<Note> notes)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var ownTags = (note.Tags ?? []).Where(NotBlank).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ownKeywords = Keywords(note);
        var ownThreadId = note.ThreadId;
        var excluded = new HashSet<string>(StringComparer.Ordinal) { note.Id };
        foreach (var id in note.Links ?? []) if (NotBlank(id)) excluded.Add(id);

        var ranked = new List<(Note Item, int Score, int Tags, int Words, bool Project, bool OtherThread)>();
        foreach (var candidate in notes)
        {
            if (candidate.Deleted || string.IsNullOrWhiteSpace(candidate.Id) || excluded.Contains(candidate.Id)) continue;
            if ((candidate.Links ?? []).Contains(note.Id, StringComparer.Ordinal)) continue;

            var sharedTags = (candidate.Tags ?? []).Where(ownTags.Contains).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            var sharedWords = Keywords(candidate).Intersect(ownKeywords, StringComparer.OrdinalIgnoreCase).Count();
            var sameProject = IsRealProject(note.ProjectId) &&
                              string.Equals(note.ProjectId, candidate.ProjectId, StringComparison.OrdinalIgnoreCase);
            var otherThread = NotBlank(ownThreadId) && NotBlank(candidate.ThreadId) &&
                              !string.Equals(ownThreadId, candidate.ThreadId, StringComparison.Ordinal);

            // Cross-dialog context is only a bonus after content/tag/project evidence exists.
            var evidence = sharedTags > 0 || sharedWords > 0 || sameProject;
            if (!evidence) continue;
            var score = sharedTags * 5 + sharedWords + (sameProject ? 3 : 0) + (otherThread ? 1 : 0);
            ranked.Add((candidate, score, sharedTags, sharedWords, sameProject, otherThread));
        }

        return ranked.OrderByDescending(x => x.Score).ThenByDescending(x => x.Item.Created)
            .Take(3).Select(x => (x.Item, BuildReason(x.Tags, x.Words, x.Project, x.OtherThread))).ToList();
    }

    private static string BuildReason(int tags, int words, bool project, bool otherThread)
    {
        var parts = new List<string>(4);
        if (tags > 0) parts.Add($"共有标签 {tags} 个");
        if (words > 0) parts.Add($"关键词重合 {words} 个");
        if (project) parts.Add("同一项目");
        if (otherThread) parts.Add("来自不同对话");
        return string.Join("、", parts);
    }

    private void EnsureConnection()
    {
        if (_connection is { State: System.Data.ConnectionState.Open }) return;
        var directory = Path.GetDirectoryName(_dbFile);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _dbFile, Pooling=false }.ToString());
        _connection.Open();
    }

    private void Insert(Note note, SqliteTransaction? transaction)
    {
        using var command = _connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO note_search(id, body) VALUES ($id, $body)";
        command.Parameters.AddWithValue("$id", note.Id);
        command.Parameters.AddWithValue("$body", SearchableText(note));
        command.ExecuteNonQuery();
    }

    private void Execute(string sql, SqliteTransaction? transaction)
    {
        using var command = _connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private void TryUpdateFts(Note note, bool deleteOnly)
    {
        try
        {
            using var transaction = _connection!.BeginTransaction();
            using (var delete = _connection.CreateCommand())
            {
                delete.Transaction = transaction;
                delete.CommandText = "DELETE FROM note_search WHERE id = $id";
                delete.Parameters.AddWithValue("$id", note.Id);
                delete.ExecuteNonQuery();
            }
            if (!deleteOnly) Insert(note, transaction);
            transaction.Commit();
        }
        catch
        {
            Indexed = false;
            CloseConnection();
        }
    }

    private void CloseConnection()
    {
        _connection?.Dispose();
        _connection = null;
    }

    private static bool Matches(Note note, string[] terms) =>
        terms.All(term => SearchableText(note).Contains(term, StringComparison.OrdinalIgnoreCase));

    private static string SearchableText(Note n) => string.Join('\n', new[]
    {
        n.Title, n.Quote, n.Thought, n.Background, n.Insight, n.Question, n.Context,
        n.ChatTitle, string.Join(' ', n.Tags ?? [])
    }.Where(NotBlank));

    private static string[] SplitTerms(string query) => (query ?? string.Empty)
        .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string QuoteFtsTerm(string term) => "\"" + term.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static HashSet<string> Keywords(Note n)
    {
        var text = string.Join('\n', new[] { n.Title, n.Quote, n.Thought, n.Background, n.Insight, n.Question, n.Context }.Where(NotBlank));
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var stopWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "这个", "那个", "我们", "你们", "他们", "可以", "如果", "因为", "所以", "但是", "然后", "一个", "一些", "没有", "不是", "进行", "使用", "通过", "对于", "以及", "已经", "可能", "应该", "其中", "自己", "什么", "怎么", "如何", "时候", "这里", "那里", "关于"
        };
        foreach (Match match in Regex.Matches(text, @"[\p{IsCJKUnifiedIdeographs}]+|[A-Za-z\p{Nd}_]{3,}"))
        {
            var token = match.Value;
            if (token.Length >= 3 && token.All(c => c is >= '\u4e00' and <= '\u9fff'))
            {
                for (var i = 0; i < token.Length - 1; i++)
                {
                    var bigram = token.Substring(i, 2);
                    if (!stopWords.Contains(bigram)) result.Add(bigram);
                }
            }
            else if (!stopWords.Contains(token)) result.Add(token);
        }
        return result;
    }

    private static bool IsRealProject(string? projectId) => NotBlank(projectId) &&
        !string.Equals(projectId, "inbox", StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(projectId, "收件箱", StringComparison.OrdinalIgnoreCase);

    private static bool NotBlank(string? value) => !string.IsNullOrWhiteSpace(value);

    public void Dispose()
    {
        if (_disposed) return;
        CloseConnection();
        _disposed = true;
        GC.SuppressFinalize(this);
    }
}
