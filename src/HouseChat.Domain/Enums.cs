namespace HouseChat.Domain;

/// <summary>A project is a society, building or township; a property is one flat, plot or house.</summary>
public enum PlaceKind { Project, Property }

public enum PlaceStatus { UnderConstruction, Ready, Occupied }

/// <summary>Where a place or fact came from. Sample marks made-up development data, never shown as real.</summary>
public enum PlaceSource { Rera, User, Sample }

/// <summary>Self-declared relation to a place. Shown as a badge on every post.</summary>
public enum MembershipRole { Owner, Resident, Tenant, Buyer, Prospect, Visitor }

/// <summary>A verified official speaks for a place: the owner of a property, or the builder of a project.</summary>
public enum OfficialKind { Owner, Builder }

public enum OfficialStatus { Pending, Verified, Revoked }

public enum PostKind { Comment, Review, Question, Update, Deal, Poll }

public enum ReactionType { Helpful, Join }

public enum ReportKind { Duplicate, Abuse, WrongInfo }

public enum ReportStatus { Open, Merged, Rejected, Resolved }
