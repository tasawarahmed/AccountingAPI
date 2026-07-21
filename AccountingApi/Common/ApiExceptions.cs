namespace AccountingApi.Common;

/// <summary>Requested entity doesn't exist. Maps to 404.</summary>
public class NotFoundException : Exception
{
    public NotFoundException(string message) : base(message) { }
    public static NotFoundException For(string entity, object id) => new($"{entity} '{id}' was not found.");
}

/// <summary>Input failed a business rule (not just shape validation). Maps to 400.</summary>
public class ValidationException : Exception
{
    public ValidationException(string message) : base(message) { }
}

/// <summary>Action conflicts with the current state of the resource (e.g. posting an already-posted entry). Maps to 409.</summary>
public class ConflictException : Exception
{
    public ConflictException(string message) : base(message) { }
}

/// <summary>Authenticated, but not permitted to act on this specific resource (e.g. a branch outside the user's access). Maps to 403.</summary>
public class ForbiddenException : Exception
{
    public ForbiddenException(string message) : base(message) { }
    public static ForbiddenException ForBranch(int branchId) => new($"You do not have access to branch {branchId}.");
}
