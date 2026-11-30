namespace HouseChat.Domain;

/// <summary>A project is a society, building or township; a property is one flat, plot or house.</summary>
public enum PlaceKind { Project, Property }

public enum PlaceStatus { UnderConstruction, Ready, Occupied }

/// <summary>Where a place or fact came from. Sample marks made-up development data, never shown as real.</summary>
public enum PlaceSource { Rera, User, Sample }

/// <summary>
/// Self-declared relation to a place (section 3.4): existing buyer, prospective buyer, tenant / resident, builder rep,
/// bank / finance, broker. Shown as a plain badge on every post; only verification adds the tick.
/// </summary>
public enum MembershipRole { Buyer, Prospect, Tenant, BuilderRep, Finance, Broker }

/// <summary>A verified official speaks for a place: the owner of a property, or the builder of a project.</summary>
public enum OfficialKind { Owner, Builder }

public enum OfficialStatus { Pending, Verified, Revoked }

public enum PostKind { Comment, Review, Question, Update, Deal, Poll, Petition }

public enum ReactionType { Helpful, Join }

public enum ReportKind { Duplicate, Abuse, WrongInfo }

public enum ReportStatus { Open, Merged, Rejected, Resolved }

/// <summary>
/// Where a flat claim stands (section 3.4). The first claim of a flat is Accepted at once; a later one is Pending until a
/// current claimant (or a moderator) accepts or declines it. Only Accepted claims give access to the home page.
/// </summary>
public enum ClaimStatus { Accepted, Pending, Declined }

/// <summary>
/// What a role may do in a topic (section 3.5): Post = messages, replies, polls and deals; Ask = questions only (and replies under
/// its own questions); Read = read only. Absent from the policy means Read. For the petition rows Post means allowed, Read means not.
/// </summary>
public enum TopicAccess { Read, Ask, Post }

/// <summary>A petition's life (section 3.5). Draft is reserved: there is no draft screen yet, so petitions open at once.</summary>
public enum PetitionStatus { Draft, Open, Closed, Removed }
