namespace Clinic.Api;

// Wire contracts of the HTTP API, mirrored by web/src/app/core/api-types.ts.
// Dates 'YYYY-MM-DD', times 'HH:mm' and schedule stamps 'YYYY-MM-DDTHH:mm' are clinic-local; money in cents.

public sealed record LoginRequest(string? Email, string? Password);
public sealed record UserDto(string Id, string Email, string DisplayName, string Role, string? DoctorId);
public sealed record LoginResponse(string AccessToken, DateTimeOffset ExpiresAt, UserDto User);

public sealed record DoctorDto(string Id, string Name, string ShortName, string Specialty, IReadOnlyList<string> ServiceIds);
public sealed record ServiceDto(string Id, string Name, int DurationMin, int PriceCents);
public sealed record MetaDto(string ClinicName, string TimeZone, string Today, int NowMin, IReadOnlyList<DoctorDto> Doctors, IReadOnlyList<ServiceDto> Services);

public sealed record MainActionDto(string To, string Label);
public sealed record AppointmentDto(
    int Id, int Version, int ClientId, string ClientName, string ClientPhone, string DoctorId, string ServiceId,
    string Date, string Start, string End, int DurationMin, int PriceCents, string Status, string Notes, string? ArrivedAt,
    IReadOnlyList<string> AllowedTransitions, MainActionDto? MainAction);

public sealed record NewClientRequest(string? FirstName, string? LastName, string? Phone);
public sealed record CreateAppointmentRequest(int? ClientId, NewClientRequest? NewClient, string? ServiceId, string? DoctorId, string? Date, string? Start, string? Notes);
public sealed record UpdateAppointmentRequest(string? ServiceId, string? DoctorId, string? Date, string? Start, string? Notes, int Version);
public sealed record ChangeStatusRequest(string? Status, int Version);

public sealed record SlotDto(string Start, bool Busy, bool Past);
public sealed record AvailabilityDto(string Date, string DoctorId, string ServiceId, string Open, string Close, IReadOnlyList<SlotDto> Slots);

public sealed record ClientSummaryDto(int Id, string FirstName, string LastName, string Phone, string Email, int? BirthYear, int Visits, string? LastVisit);
public sealed record LastVisitDto(string Date, string ServiceName);
public sealed record ClientDetailDto(
    ClientSummaryDto Client, int NoShows, long SpendCents, LastVisitDto? LastVisit, AppointmentDto? NextAppointment,
    IReadOnlyList<AppointmentDto> Upcoming, IReadOnlyList<AppointmentDto> History);

public sealed record ReminderDto(
    int Id, int AppointmentId, string ClientName, string ClientPhone, string AppointmentDate, string AppointmentStart, string DoctorShortName,
    string Status, string ScheduledAt, string? SentAt, string? AttemptedAt, int Attempts, string? Error, string MessageText, bool CanSend, string? Note);
public sealed record ReminderCountsDto(int Pending, int Failed, int Sent, int All);

public sealed record DayCountDto(string Date, int Count);
public sealed record HourCountDto(int Hour, int Count);
public sealed record ServiceRevenueDto(string Id, string Name, long DoneCents, long ProjectedCents);
public sealed record WeekStatsDto(
    string From, string To, int Bookings, int Cancellations, int NoShows, int DoneCount, double? NoShowRate,
    long RevenueDoneCents, long RevenueProjectedCents, IReadOnlyList<DayCountDto> Days, IReadOnlyList<HourCountDto> Hours, IReadOnlyList<ServiceRevenueDto> Services);

public sealed record AuditChangeDto(string? From, string? To);
public sealed record AuditEntryDto(
    long Id, DateTimeOffset At, string ActorEmail, string ActorRole, string Action, string EntityType, string? EntityId, string Summary,
    IReadOnlyDictionary<string, AuditChangeDto>? Changes);

public sealed record Paged<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);
