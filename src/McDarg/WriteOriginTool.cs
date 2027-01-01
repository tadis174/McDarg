using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McDarg;

/// <summary>The tool write_origin. Its description and parameters stand word for word in docs/interface.md.</summary>
[McpServerToolType]
internal sealed class WriteOriginTool
{
    static readonly string[] Ratings = ["reliable", "untested", "not-reliable"];

    public const string Description = """
        Records an origin or changes one: who or what brought forth sources, such as a person, a website, a project, a book or a measurement of our own. To create one, leave out id; to change one, pass its id and the sealed value from reading it in the full form. Every call names your exact model name. Search by kind and location first, so that no origin is recorded twice.

        title names the origin, location says where it is found, such as a website's address or a repository's path, and description says who or what it is.

        rating judges how reliable the origin is, and every source of the origin inherits the rating: reliable, when the origin is competent for the matter and its past information proved accurate, or at once where it is plainly competent, such as a project's own code, a measurement of our own or a maker's documentation of its own product; untested, when there is no experience with it yet, which is where every other origin starts; not-reliable, when it is not competent for the matter or its past information proved wrong. The user's own words have the user as their origin.

        The full form of an origin shows its record: of the statements its sources state or contradict explicitly, how many a source of another origin confirms and how many one contradicts. When the record no longer fits the rating, the origin waits on the list of waiting work, and you rate it anew or confirm the rating by giving it again.
        """;

    [McpServerTool(Name = "write_origin", OpenWorld = false)]
    [Description(Description)]
    public static CallToolResult WriteOrigin(
        DataFolder data,
        Viewer viewer,
        Seals seals,
        McpServer server,
        [Description("The origin to change; left out to create one.")] string? id = null,
        [Description("The origin's sealed value; with `id` only.")] string? @sealed = null,
        [Description("Required.")] string? model = null,
        [Description("What the origin is called. Required to create.")] string? title = null,
        [Description("Where the origin is found.")] string? location = null,
        [Description("Who or what the origin is.")] string? description = null,
        [Description("The judgment of how reliable it is; `untested` when a new origin gives none."), AllowedValues("reliable", "untested", "not-reliable")] string? rating = null) =>
        Tools.Writing(data, viewer, model, (store, model) =>
        {
            Origin? old = null;
            bool anew = false;
            if (id is not null)
            {
                var (entry, faulty, refusal) = Tools.Target(store, seals, id, @sealed, Kind.Origin);
                if (refusal is not null)
                    return refusal;
                (old, anew) = ((Origin?)entry, faulty);
            }
            else if (@sealed is not null)
                return Tools.Refuse("sealed goes with id, to change an existing origin; leave both out to create one.");

            string? newTitle = title is null ? null : Tools.Clean(title);
            string? newLocation = location is null ? null : Tools.Clean(location);
            if (old is null && newTitle is null)
                return Tools.Refuse("title is missing, which a new origin requires.");
            if (old is not null && newTitle is null && location is null && description is null && rating is null)
                return Tools.Refuse("The call changes nothing: give title, location, description or rating.");
            if (newTitle is not null && Tools.OneLineOnly("title", newTitle) is { } badTitle)
                return badTitle;
            if (newLocation is { Length: > 0 } && Tools.OneLineOnly("location", newLocation) is { } badLocation)
                return badLocation;
            if (rating is not null && !Ratings.Contains(rating))
                return Tools.Refuse($"rating is {rating}, where reliable, untested or not-reliable belongs.");

            var stamp = Tools.StampOf(server, model);
            string level = rating ?? old?.Rating ?? "untested";
            var origin = new Origin(
                id ?? Ids.New(Kind.Origin, store.Exists),
                newTitle ?? old!.Title,
                newLocation is null ? old?.Location : newLocation.Length == 0 ? null : newLocation,
                level,
                // The time a level was set stays when a model gives the same level again, so that a confirmation marks nothing.
                old is not null && old.Rating == level ? old.RatingSince : stamp.At,
                rating is null && old is not null ? old.RatingJudged : stamp,
                description is null ? old?.Description ?? "" : Tools.Clean(description));
            if (origin == old)
                return Tools.Answer($"{origin.Id} {origin.Title} unchanged, sealed {Tools.SealOf(store, seals, origin.Id)}");
            var change = new Change(store, stamp);
            change.Put(origin);
            change.Commit();

            string done = old is not null ? "changed" : anew ? "written anew" : "created";
            string rated = old is null ? $", rated {level}"
                : rating is null ? ""
                : old.Rating == level ? $", rating {level} confirmed"
                : $", rated {level}";
            string marked = old is not null && old.Rating != level
                ? Tools.MarkedLine(store, store.ReferrersOf(origin.Id).Where(store.Sources.ContainsKey).SelectMany(source => Tools.RestingOn(store, source)), " resting on its sources")
                : "";
            return Tools.Answer($"{origin.Id} {origin.Title} {done}{rated}, sealed {Tools.SealOf(store, seals, origin.Id)}{marked}");
        });
}
