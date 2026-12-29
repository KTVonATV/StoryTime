using Microsoft.AspNetCore.Components.Forms;

namespace StoryTime.Web.Services;

/// <summary>Reads the photos a person picked, and says plainly which ones were left out and why.</summary>
public static class PhotoPicker
{
    public const int MaxPhotos = 12;
    public const long MaxBytes = 12 * 1024 * 1024;

    public static async Task<(List<(string FileName, string ContentType, byte[] Bytes)> Files, string? Skipped)> ReadAsync(
        InputFileChangeEventArgs e)
    {
        var picked = e.GetMultipleFiles(int.MaxValue);
        var files = new List<(string FileName, string ContentType, byte[] Bytes)>();
        foreach (var file in picked.Where(f => f.Size <= MaxBytes).Take(MaxPhotos))
        {
            await using var stream = file.OpenReadStream(MaxBytes);
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms);
            files.Add((file.Name, file.ContentType ?? "application/octet-stream", ms.ToArray()));
        }

        var tooBig = picked.Where(f => f.Size > MaxBytes).Select(f => f.Name).ToList();
        var overLimit = picked.Count - tooBig.Count - files.Count;
        var notes = new List<string>();
        if (tooBig.Count > 0)
            notes.Add($"Over 12 MB, not uploaded: {string.Join(", ", tooBig.Take(3))}{(tooBig.Count > 3 ? $" and {tooBig.Count - 3} more" : "")}.");
        if (overLimit > 0)
            notes.Add($"You can upload {MaxPhotos} photos at a time, so {overLimit} {(overLimit == 1 ? "was" : "were")} left out. Pick {(overLimit == 1 ? "it" : "them")} again to add {(overLimit == 1 ? "it" : "them")}.");
        return (files, notes.Count == 0 ? null : string.Join(" ", notes));
    }
}
