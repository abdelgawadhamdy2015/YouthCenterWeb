using AutoMapper;
using YouthCenterWeb.YouthCenterWeb.Application.Common.Enums;
using YouthCenterWeb.YouthCenterWeb.Application.Common.Exeptions;
using YouthCenterWeb.YouthCenterWeb.Application.Common.helper;
using YouthCenterWeb.YouthCenterWeb.Application.Common.Helpers;
using YouthCenterWeb.YouthCenterWeb.Application.Common.ICupScheduler;
using YouthCenterWeb.YouthCenterWeb.Application.DTOs.Cups;
using YouthCenterWeb.YouthCenterWeb.Application.Interfaces;
using YouthCenterWeb.YouthCenterWeb.Domain.Entities;
using YouthCenterWeb.YouthCenterWeb.Domain.Interfaces;
using YouthCenterWeb.YouthCenterWeb.Infrastructure.Helpers;
using YouthCenterWeb.YouthCenterWeb.Infrastructure.Repositories;

namespace YouthCenterWeb.YouthCenterWeb.Application.Services
{
    public class CupService(
        ICupRepo cupRepo,
        INotificationService notificationService,
        IYouthCenterActivityRepo youthCenterActivityRepo,
        IAvailabilityRepo availabilityRepo,
        IUserRepo userRepo,
        ICupScheduler scheduler,
        ILiveUpdateNotifier liveNotifier,
        IMapper mapper) : ICupService
    {
        private readonly ICupRepo _cupRepo = cupRepo;
        private readonly IYouthCenterActivityRepo _activityRepo = youthCenterActivityRepo;
        private readonly IAvailabilityRepo _availabilityRepo = availabilityRepo;
        private readonly IMapper _mapper = mapper;
        private const int MaxKnockoutTeams = 32;



        // ─────────────────────────────────────────────────────────────────────
        // AUTHORIZATION HELPERS
        // ─────────────────────────────────────────────────────────────────────

        private static void RequireAdmin(UserRole callerRole)
        {
            if (callerRole != UserRole.Admin &&
                callerRole != UserRole.SuperAdmin)
                throw new UnauthorizedAccessException();
        }

        private async Task RequireSameCenter(Cup cup, int callerYouthCenterId)
        {
            var activity = await _activityRepo.GetByIdAsync(cup.YouthCenterActivityId);
            if (activity?.YouthCenterId != callerYouthCenterId)
                throw new UnauthorizedAccessException();
        }

        private async Task RequireAdminOfCup(Cup cup, UserRole callerRole, int callerYouthCenterId)
        {
            RequireAdmin(callerRole);
            await RequireSameCenter(cup, callerYouthCenterId);
        }

        // ─────────────────────────────────────────────────────────────────────
        // NOTIFICATION HELPERS
        // ─────────────────────────────────────────────────────────────────────

        private async Task NotifyActivityTopicAsync(
            Cup cup, string title, string body, string eventName)
        {
            var ya = await _activityRepo.GetByIdAsync(cup.YouthCenterActivityId);
            if (ya is null) return;

            await notificationService.BroadcastToActivityAsync(
                activityId: ya.ActivityId,
                topic: NotificationTopics.Activity(ya.ActivityId),
                title: title,
                body: body,
                type: "cup",
                targetId: cup.Id,
                data: new Dictionary<string, string> { ["event"] = eventName });
        }

        private async Task NotifyCupStatusChangeAsync(Cup cup)
        {
            var (body, eventName) = cup.Status switch
            {
                CupStatus.RegistrationOpen => (
                    $"Registration is now open for {cup.NameEn}. Join now!",
                    "cup_registration_open"),
                CupStatus.GroupStage => (
                    $"The group stage has begun for {cup.NameEn}. Check your matches!",
                    "cup_group_stage_started"),
                CupStatus.KnockoutStage => (
                    $"The knockout stage has begun for {cup.NameEn}. Good luck to all qualifiers!",
                    "cup_knockout_stage_started"),
                CupStatus.Completed => (
                    $"{cup.NameEn} has concluded. Thanks for a great tournament!",
                    "cup_completed"),
                CupStatus.Cancelled => (
                    $"{cup.NameEn} has been cancelled.",
                    "cup_cancelled"),
                _ => (null, null)
            };

            if (body is null) return;

            await NotifyActivityTopicAsync(cup, cup.NameEn, body, eventName!);
        }

        /// بعد بدء دور المجموعات: إشعار الحالة + (لو تلقائي) إشعار الجدول للكباتن
        private async Task AfterGroupStageStartedAsync(Cup cup)
        {
            await NotifyCupStatusChangeAsync(cup);
            if (cup.ScheduleMode == CupScheduleMode.Automatic)
                await NotifyScheduleReadyAsync(cup);
        }

        /// لكل كابتن (لو موجود): ميعاد أول مباراة لفريقه
        private async Task NotifyScheduleReadyAsync(Cup cup)
        {
            var matches = (await _cupRepo.GetMatchesByCupAsync(cup.Id))
                .Where(m => m.ScheduledAt != null).ToList();
            if (matches.Count == 0) return;

            var teams = await _cupRepo.GetAcceptedTeamsByCupAsync(cup.Id);
            foreach (var t in teams.Where(t => t.CaptainUserId != null))
            {
                var first = matches
                    .Where(m => m.TeamAId == t.Id || m.TeamBId == t.Id)
                    .OrderBy(m => m.ScheduledAt)
                    .FirstOrDefault();

                var body = first is null
                    ? $"The match schedule for \"{cup.NameEn}\" is ready."
                    : $"The schedule for \"{cup.NameEn}\" is ready. Your first match: {first.ScheduledAt:ddd dd MMM, HH:mm}.";

                try
                {
                    await notificationService.SendToUserAsync(
                        userId: t.CaptainUserId!.Value,
                        title: cup.NameEn,
                        body: body,
                        type: "cup",
                        targetId: cup.Id);
                }
                catch { /* فشل إشعار واحد ما يوقفش الباقي */ }
            }
        }

        // ─────────────────────────────────────────────────────────────────────
        #region READ OPERATIONS
        // ─────────────────────────────────────────────────────────────────────

        public async Task<CupDto> GetByIdAsync(int id)
        {
            var cup = await _cupRepo.GetByIdAsync(id)
                    ?? throw new NotFoundException(
                        messageAr: "لم يتم العثور على البطولة المطلوبة.",
                        messageEn: "Cup not found.");

            return _mapper.Map<CupDto>(cup);
        }

        public async Task<CupDetailDto> GetByIdWithDetailsAsync(int id)
        {
            var cup = await _cupRepo.GetByIdWithDetailsAsync(id)
                    ?? throw new NotFoundException(
                        messageAr: "لم يتم العثور على البطولة المطلوبة.",
                        messageEn: "Cup not found.");

            var dto = _mapper.Map<CupDetailDto>(cup);
            foreach (var g in cup.Groups)
            {
                var order = StandingsRanker.Rank(g.Teams, g.Matches)
                    .Select((t, i) => (t.Id, i)).ToDictionary(x => x.Id, x => x.i);
                var gd = dto.Groups.First(x => x.Id == g.Id);
                gd.Teams = gd.Teams.OrderBy(t => order[t.Id]).ToList();
            }
            return dto;
        }

        public async Task<IEnumerable<CupDto>> GetAllAsync()
        {
            var cups = await _cupRepo.GetAllAsync();
            return _mapper.Map<IEnumerable<CupDto>>(cups);
        }

        public async Task<IEnumerable<CupDto>> GetByStatusAsync(CupStatus status)
        {
            var cups = await _cupRepo.GetByStatusAsync(status);
            return _mapper.Map<IEnumerable<CupDto>>(cups);
        }

        public async Task<IEnumerable<CupDto>> GetByYouthCenterAsync(int youthCenterId)
        {
            var cups = await _cupRepo.GetByYouthCenterAsync(youthCenterId);
            return _mapper.Map<IEnumerable<CupDto>>(cups);
        }

        public async Task<IEnumerable<CupDto>> GetByActivityAsync(int activityId)
        {
            var cups = await _cupRepo.GetByActivityAsync(activityId);
            return _mapper.Map<IEnumerable<CupDto>>(cups);
        }

        public async Task<IEnumerable<CupGroupDto>> GetGroupsAsync(int cupId)
        {
            var groups = await _cupRepo.GetGroupsByCupAsync(cupId);
            return _mapper.Map<IEnumerable<CupGroupDto>>(groups);
        }

        public async Task<IEnumerable<CupStandingDto>> GetGroupStandingsAsync(int groupId)
        {
            var group = await _cupRepo.GetGroupByIdAsync(groupId)
                ?? throw new NotFoundException(
                    messageAr: "لم يتم العثور على المجموعة المطلوبة.",
                    messageEn: "Group not found.");


            var standings = StandingsRanker.Rank(group.Teams, group.Matches);
            return _mapper.Map<IEnumerable<CupStandingDto>>(standings);
        }

        public async Task<CupBracketDto> GetBracketAsync(int cupId)
        {
            var matches = await _cupRepo.GetMatchesByCupAsync(cupId);

            return new CupBracketDto
            {
                GroupMatches = matches
                    .Where(x => x.GroupId != null)
                    .Select(_mapper.Map<CupMatchDto>)
                    .ToList(),

                KnockoutMatches = matches
                    .Where(x => x.GroupId == null)
                    .Select(_mapper.Map<CupMatchDto>)
                    .ToList()
            };
        }

        public async Task<IEnumerable<CupTeamDto>> GetPendingRequestsAsync(int cupId, UserRole role, int centerId)
        {
            var cup = await _cupRepo.GetByIdAsync(cupId)
                ?? throw new NotFoundException("Cup", cupId);
            await RequireAdminOfCup(cup, role, centerId);
            var teams = await _cupRepo.GetPendingTeamsByCupAsync(cupId);
            return _mapper.Map<IEnumerable<CupTeamDto>>(teams);
        }

        public async Task<IEnumerable<CupTeamDto>> GetAllTeamsAsync(int cupId)
        {
            var teams = await _cupRepo.GetTeamsByCupAsync(cupId);
            return _mapper.Map<IEnumerable<CupTeamDto>>(teams);
        }

        public async Task<IEnumerable<UserLookupDto>> SearchCaptainsAsync(string email)
        {
            var term = (email ?? "").Trim();
            if (term.Length < 3) return [];          // يمنع استعراض كل المستخدمين
            var users = await userRepo.SearchPlayersByEmailAsync(term, 8);
            return users.Select(u => new UserLookupDto
            {
                Id = u.Id,
                Name = u.Name,
                Email = u.Email
            });
        }
        #endregion

        // ─────────────────────────────────────────────────────────────────────
        #region CREATE
        // ─────────────────────────────────────────────────────────────────────

        public async Task<CupDto> CreateAsync(
            CreateCupDto dto,
            int adminId,
            UserRole callerRole,
            int callerYouthCenterId)
        {
            RequireAdmin(callerRole);

            var activity = await _activityRepo.GetByIdAsync(dto.YouthCenterActivityId)
                ?? throw new NotFoundException(
                    messageAr: "لم يتم العثور على نشاط مركز الشباب المحدد.",
                    messageEn: $"Youth center activity ({dto.YouthCenterActivityId}) was not found.");

            if (activity.YouthCenterId != callerYouthCenterId)
                throw new BusinessException(
                    messageAr: "يمكن للمسؤول إنشاء البطولة لمركز شبابه فقط.",
                    messageEn: "Admin can only create a cup for their own youth center.");

            var cup = _mapper.Map<Cup>(dto);
            cup.YouthCenterActivityId = dto.YouthCenterActivityId;
            cup.CreatedByAdminId = adminId;
            cup.Status = CupStatus.Draft;
            cup.CurrentTeamCount = 0;
            cup.CreatedAt = DateTime.UtcNow;

            ValidateCupStructure(dto.Format, dto.MaxTeams, dto.GroupSize,
     dto.TeamsAdvancingPerGroup, dto.WildcardsAdvancing);

            ValidateSchedule(cup);

            if (dto.RegistrationDeadline <= DateTime.UtcNow)
                throw new BusinessException(
                    messageAr: "الموعد النهائي للتسجيل يجب أن يكون في المستقبل.",
                    messageEn: "Registration deadline must be in the future.");

            if (dto.StartDate <= DateTime.UtcNow)
                throw new BusinessException(
                    messageAr: "تاريخ بداية البطولة يجب أن يكون في المستقبل.",
                    messageEn: "Cup start date must be in the future.");

            if (dto.StartDate <= dto.RegistrationDeadline)
                throw new BusinessException(
                    messageAr: "تاريخ بداية البطولة يجب أن يكون بعد الموعد النهائي للتسجيل.",
                    messageEn: "Start date must be after the registration deadline.");

            if (dto.EntryFee < 0)
                throw new BusinessException(
                    messageAr: "رسوم الاشتراك لا يمكن أن تكون سالبة.",
                    messageEn: "Entry fee cannot be negative.");

            await _cupRepo.CreateAsync(cup);

            return _mapper.Map<CupDto>(cup);
        }
        #endregion

        // ─────────────────────────────────────────────────────────────────────
        #region UPDATE
        // ─────────────────────────────────────────────────────────────────────

        public async Task<CupDto> UpdateAsync(
            int cupId,
            UpdateCupDto dto,
            UserRole callerRole,
            int callerYouthCenterId)
        {
            var cup = await _cupRepo.GetByIdAsync(cupId)
                    ?? throw new NotFoundException(
                        messageAr: $"لم يتم العثور على البطولة بالمعرف ({cupId}).",
                        messageEn: $"Cup ({cupId}) was not found.");

            await RequireAdminOfCup(cup, callerRole, callerYouthCenterId);

            if (cup.Status == CupStatus.Completed || cup.Status == CupStatus.Cancelled)
                throw new BusinessException(
                    messageAr: $"لا يمكن تعديل البطولة لأن حالتها الحالية هي '{cup.Status}'.",
                    messageEn: $"Cannot update a cup with status '{cup.Status}'.");

            // ── Description ───────────────────────────────────────────────────
            if (dto.Description != null)
                cup.Description = dto.Description.Trim().Length == 0
                    ? null
                    : dto.Description.Trim();

            // ── Status transition ─────────────────────────────────────────────
            bool statusChanged = false;
            if (dto.Status != null)
            {
                ValidateStatusTransition(cup.Status, (CupStatus)dto.Status!);
                statusChanged = cup.Status != (CupStatus)dto.Status!;
                cup.Status = (CupStatus)dto.Status!;
            }

            bool registrationHasStarted =
                cup.Status == CupStatus.RegistrationOpen ||
                cup.Status == CupStatus.GroupStage ||
                cup.Status == CupStatus.KnockoutStage;

            if (!string.IsNullOrWhiteSpace(dto.NameAr))
                cup.NameAr = dto.NameAr.Trim();

            if (!string.IsNullOrWhiteSpace(dto.NameEn))
                cup.NameEn = dto.NameEn.Trim();

            if (!registrationHasStarted)
            {
                var finalMaxTeams = dto.MaxTeams ?? cup.MaxTeams;
                var finalGroupSize = dto.GroupSize ?? cup.GroupSize;
                var finalAdvancing =
                    dto.TeamsAdvancingPerGroup ?? cup.TeamsAdvancingPerGroup;
                var finalFormat = dto.Format ?? cup.Format;

                var finalWild = dto.WildcardsAdvancing ?? cup.WildcardsAdvancing;
                ValidateCupStructure(finalFormat, finalMaxTeams, finalGroupSize, finalAdvancing, finalWild);
                cup.MaxTeams = finalMaxTeams;
                cup.GroupSize = finalGroupSize;
                cup.TeamsAdvancingPerGroup = finalAdvancing;
                cup.WildcardsAdvancing = finalWild;
                cup.Format = finalFormat;

            }
            else
            {
                bool structureChanged =
                    (dto.MaxTeams.HasValue && dto.MaxTeams.Value != cup.MaxTeams) ||
                    (dto.GroupSize.HasValue && dto.GroupSize.Value != cup.GroupSize) ||
                    (dto.TeamsAdvancingPerGroup.HasValue &&
                     dto.TeamsAdvancingPerGroup.Value != cup.TeamsAdvancingPerGroup) ||
                    (dto.Format.HasValue && dto.Format.Value != cup.Format) || (dto.WildcardsAdvancing.HasValue && dto.WildcardsAdvancing.Value != cup.WildcardsAdvancing);

                if (structureChanged)
                    throw new BusinessException(
                        messageAr: "لا يمكن تغيير إعدادات نظام البطولة أو عدد الفرق أو حجم المجموعات بعد بدء التسجيل.",
                        messageEn: "Cup format, team count and group settings cannot be changed after registration starts.");
            }

            // ── Schedule settings (قبل/أثناء دور المجموعات) ──────────────────
            bool scheduleEditable = cup.Status is CupStatus.Draft
                or CupStatus.RegistrationOpen or CupStatus.GroupStage;

            if (scheduleEditable)
            {
                cup.ScheduleMode = dto.ScheduleMode ?? cup.ScheduleMode;
                cup.DailyStartTime = dto.DailyStartTime ?? cup.DailyStartTime;
                cup.DailyEndTime = dto.DailyEndTime ?? cup.DailyEndTime;
                cup.MatchDurationMinutes = dto.MatchDurationMinutes ?? cup.MatchDurationMinutes;
                cup.HalftimeMinutes = dto.HalftimeMinutes ?? cup.HalftimeMinutes;
                cup.BreakBetweenMatchesMinutes = dto.BreakBetweenMatchesMinutes ?? cup.BreakBetweenMatchesMinutes;
                cup.PlayDaysMask = dto.PlayDaysMask ?? cup.PlayDaysMask;
                cup.RestDaysBetweenRounds = dto.RestDaysBetweenRounds ?? cup.RestDaysBetweenRounds;

                ValidateSchedule(cup);
            }

            bool datesEditable =
                cup.Status == CupStatus.Draft ||
                cup.Status == CupStatus.RegistrationOpen;

            if (datesEditable)
            {
                var finalDeadline =
                    dto.RegistrationDeadline ?? cup.RegistrationDeadline;

                var finalStartDate =
                    dto.StartDate ?? cup.StartDate;

                if (dto.RegistrationDeadline.HasValue &&
                    finalDeadline <= DateTime.UtcNow)
                {
                    throw new BusinessException(
                        messageAr: "الموعد النهائي للتسجيل يجب أن يكون في المستقبل.",
                        messageEn: "Registration deadline must be in the future.");
                }

                if (dto.StartDate.HasValue &&
                    finalStartDate <= DateTime.UtcNow)
                {
                    throw new BusinessException(
                        messageAr: "تاريخ البداية يجب أن يكون في المستقبل.",
                        messageEn: "Start date must be in the future.");
                }

                if (finalDeadline != default &&
                    finalStartDate != default &&
                    finalStartDate <= finalDeadline)
                {
                    throw new BusinessException(
                        messageAr: "تاريخ البداية يجب أن يكون بعد الموعد النهائي للتسجيل.",
                        messageEn: "Start date must be after the registration deadline.");
                }

                if (dto.RegistrationDeadline.HasValue)
                    cup.RegistrationDeadline = finalDeadline;

                if (dto.StartDate.HasValue)
                    cup.StartDate = finalStartDate;

                if (dto.EntryFee.HasValue)
                {
                    if (dto.EntryFee.Value < 0)
                        throw new BusinessException(
                            messageAr: "رسوم الاشتراك لا يمكن أن تكون سالبة.",
                            messageEn: "Entry fee cannot be negative.");

                    cup.EntryFee = dto.EntryFee.Value == 0
                        ? null
                        : dto.EntryFee.Value;
                }
            }

            await _cupRepo.UpdateAsync(cup);

            if (statusChanged)
                await NotifyCupStatusChangeAsync(cup);

            return _mapper.Map<CupDto>(cup);
        }
        #endregion

        // ─────────────────────────────────────────────────────────────────────
        #region DELETE
        // ─────────────────────────────────────────────────────────────────────

        public async Task DeleteAsync(
            int cupId,
            UserRole callerRole,
            int callerYouthCenterId)
        {
            var cup = await _cupRepo.GetByIdAsync(cupId)
                    ?? throw new NotFoundException(
                        messageAr: $"لم يتم العثور على البطولة بالمعرف ({cupId}).",
                        messageEn: $"Cup ({cupId}) was not found.");

            await RequireAdminOfCup(cup, callerRole, callerYouthCenterId);

            if (cup.Status != CupStatus.Draft && cup.Status != CupStatus.Cancelled)
                throw new BusinessException(
                    messageAr: $"لا يمكن حذف البطولة لأن حالتها الحالية هي '{cup.Status}'. يمكن حذف الأكواب في مرحلة المسودة أو الملغاة فقط.",
                    messageEn: $"Cannot delete a cup with status '{cup.Status}'. Only Draft or Cancelled cups can be deleted.");

            await _cupRepo.DeleteAsync(cupId);
        }
        #endregion

        // ─────────────────────────────────────────────────────────────────────
        #region JOIN REQUESTS
        // ─────────────────────────────────────────────────────────────────────

        public async Task<CupTeamDto> SubmitJoinRequestAsync(
            int cupId,
            int userId,
            string teamName)
        {
            Cup cup = await _cupRepo.GetByIdAsync(cupId)
                   ?? throw new NotFoundException(
                       messageAr: "لم يتم العثور على البطولة المطلوبة.",
                       messageEn: "Cup not found.");

            if (cup.Status != CupStatus.RegistrationOpen)
                throw new BusinessException(
                    messageAr: $"هذا البطولة لا يقبل التسجيل حالياً (الحالة الحالية: '{cup.Status}').",
                    messageEn: $"This cup is not accepting registrations (current status: '{cup.Status}').");

            if (cup.CurrentTeamCount >= cup.MaxTeams)
                throw new BusinessException(
                    messageAr: $"هذا البطولة ممتلئة ({cup.MaxTeams}/{cup.MaxTeams} فريق).",
                    messageEn: $"This cup is full ({cup.MaxTeams}/{cup.MaxTeams} teams).");

            if (cup.RegistrationDeadline <= DateTime.UtcNow)
                throw new BusinessException(
                    messageAr: "انتهت فترة التسجيل في هذه البطولة.",
                    messageEn: "Registration deadline has passed.");

            if (string.IsNullOrWhiteSpace(teamName))
                throw new BusinessException(
                    messageAr: "يجب إدخال اسم الفريق.",
                    messageEn: "Team name is required.");

            if (teamName.Length > 100)
                throw new BusinessException(
                    messageAr: "اسم الفريق يجب ألا يتجاوز 100 حرف.",
                    messageEn: "Team name cannot exceed 100 characters.");

            var existing = await _cupRepo.GetTeamByCupAndUserAsync(cupId, userId);
            if (existing != null)
            {
                bool isPending = existing.Status == CupTeamStatus.Pending;
                throw new BusinessException(
                    messageAr: isPending
                        ? "لديك طلب انضمام معلق بالفعل لهذا البطولة."
                        : "أنت مسجل بالفعل في هذا البطولة.",
                    messageEn: isPending
                        ? "You already have a pending request for this cup."
                        : "You already have an active registration for this cup.");
            }

            var team = new CupTeam
            {
                CupId = cupId,
                CaptainUserId = userId,
                TeamName = teamName.Trim(),
                Status = CupTeamStatus.Pending,
                RegisteredAt = DateTime.UtcNow
            };

            await _cupRepo.CreateTeamAsync(team);

            await notificationService.SendToUserAsync(
                userId: cup.CreatedByAdminId,
                title: cup.NameEn,
                body: $"A new team has requested to join the \"{cup.NameEn}\" tournament. Review the request to approve or reject it.",
                type: "cup", targetId: cup.Id);

            return _mapper.Map<CupTeamDto>(team);
        }
        #endregion

        // ─────────────────────────────────────────────────────────────────────
        #region ADD TEAM BY ADMIN
        // ─────────────────────────────────────────────────────────────────────

        public async Task<CupTeamDto> AddTeamByAdminAsync(
            int cupId, string teamName, int? captainUserId,
            UserRole callerRole, int callerYouthCenterId)
        {
            CupTeam? created = null;
            Cup? updatedCup = null;
            bool filled = false;

            await _cupRepo.ExecuteInTransactionAsync(async () =>
            {
                var cup = await _cupRepo.GetByIdForUpdateAsync(cupId)
                    ?? throw new NotFoundException(
                        messageAr: "لم يتم العثور على البطولة.",
                        messageEn: "Cup not found.");

                await RequireAdminOfCup(cup, callerRole, callerYouthCenterId);

                // الكابتن اختياري؛ لو متحدد لازم يكون لاعب صالح وغير مسجل
                if (captainUserId is int cid)
                {
                    var user = await userRepo.GetByIdAsync(cid);
                    if (user is null || user.IsDeleted || user.Role != UserRole.User)
                        throw new BusinessException(
                            "المستخدم غير صالح ككابتن.",
                            "This user cannot be a captain.");

                    if (await _cupRepo.GetTeamByCupAndUserAsync(cupId, cid) != null)
                        throw new BusinessException(
                            "هذا اللاعب مسجل بالفعل في البطولة.",
                            "This player is already registered in this cup.");
                }

                if (cup.Status != CupStatus.RegistrationOpen)
                    throw new BusinessException(
                        "لا يمكن إضافة فرق إلا أثناء التسجيل.",
                        "Teams can only be added while registration is open.");

                if (cup.CurrentTeamCount >= cup.MaxTeams)
                    throw new BusinessException("البطولة ممتلئة.", "The cup is full.");

                if (string.IsNullOrWhiteSpace(teamName) || teamName.Length > 100)
                    throw new BusinessException("اسم الفريق غير صالح.", "Invalid team name.");

                var team = new CupTeam
                {
                    CupId = cupId,
                    CaptainUserId = captainUserId,
                    TeamName = teamName.Trim(),
                    Status = CupTeamStatus.Pending,
                    RegisteredAt = DateTime.UtcNow
                };
                created = await _cupRepo.CreateTeamAsync(team);

                updatedCup = await _cupRepo.AcceptTeamAndIncrementCountAsync(created.Id);

                if (updatedCup.CurrentTeamCount == updatedCup.MaxTeams)
                {
                    await StartCompetitionAsync(updatedCup);
                    filled = true;
                }
            });

            // إشعار الكابتن المربوط (لو موجود)
            if (captainUserId != null && created != null)
            {
                try
                {
                    await notificationService.SendToUserAsync(
                        userId: captainUserId.Value,
                        title: updatedCup!.NameEn,
                        body: $"You were added as captain of team \"{created.TeamName}\" in \"{updatedCup.NameEn}\".",
                        type: "cup", targetId: updatedCup.Id);
                }
                catch { }
            }

            if (filled) await AfterGroupStageStartedAsync(updatedCup!);

            return _mapper.Map<CupTeamDto>(created);
        }
        #endregion

        // ─────────────────────────────────────────────────────────────────────
        #region ACCEPT / REJECT
        // ─────────────────────────────────────────────────────────────────────

        public async Task AcceptJoinRequestAsync(
            int teamId,
            UserRole callerRole,
            int callerYouthCenterId)
        {
            var cupId = await _cupRepo.GetCupIdByTeamIdAsync(teamId)
                ?? throw new NotFoundException(
                    messageAr: $"لم يتم العثور على الفريق بالمعرف ({teamId}).",
                    messageEn: $"Team ({teamId}) was not found.");

            Cup? updatedCup = null;
            CupTeam? acceptedTeam = null;
            bool cupCompleted = false;

            await _cupRepo.ExecuteInTransactionAsync(async () =>
            {
                var cup = await _cupRepo.GetByIdForUpdateAsync(cupId)
                    ?? throw new NotFoundException(
                        messageAr: "لم يتم العثور على البطولة المطلوبة.",
                        messageEn: "Cup not found.");

                await RequireAdminOfCup(cup, callerRole, callerYouthCenterId);

                var team = await _cupRepo.GetTeamByIdAsync(teamId)
                    ?? throw new NotFoundException(
                        messageAr: $"لم يتم العثور على الفريق بالمعرف ({teamId}).",
                        messageEn: $"Team ({teamId}) was not found.");

                if (team.CupId != cupId)
                    throw new BusinessException(
                        messageAr: "الفريق لا ينتمي إلى هذه البطولة.",
                        messageEn: "The team does not belong to this cup.");

                if (team.Status != CupTeamStatus.Pending)
                    throw new BusinessException(
                        messageAr: $"لا يمكن قبول هذا الطلب لأن حالته الحالية هي '{team.Status}'.",
                        messageEn: $"This request is already '{team.Status}' and cannot be accepted again.");

                if (cup.Status != CupStatus.RegistrationOpen)
                    throw new BusinessException(
                        messageAr: $"لا يمكن قبول الطلبات عندما تكون حالة البطولة '{cup.Status}'.",
                        messageEn: $"Cannot accept requests when cup status is '{cup.Status}'.");

                if (cup.CurrentTeamCount >= cup.MaxTeams)
                    throw new BusinessException(
                        messageAr: "البطولة ممتلئة بالفعل. يرجى رفض هذا الطلب بدلاً من ذلك.",
                        messageEn: "The cup is already full. Reject this request instead.");

                updatedCup = await _cupRepo.AcceptTeamAndIncrementCountAsync(teamId);
                acceptedTeam = team;

                if (updatedCup.CurrentTeamCount == updatedCup.MaxTeams)
                {
                    await StartCompetitionAsync(updatedCup);
                    cupCompleted = true;
                }
            });

            if (acceptedTeam?.CaptainUserId is int captainId)
            {
                await notificationService.SendToUserAsync(
                    userId: captainId,
                    title: updatedCup!.NameEn,
                    body: $"Your team's request to join the \"{updatedCup.NameEn}\" tournament has been approved. Good luck!",
                    type: "cup",
                    targetId: updatedCup.Id);
            }

            if (cupCompleted)
                await AfterGroupStageStartedAsync(updatedCup!);
        }

        public async Task RejectJoinRequestAsync(
            int teamId,
            UserRole callerRole,
            int callerYouthCenterId)
        {
            var cupId = await _cupRepo.GetCupIdByTeamIdAsync(teamId)
                ?? throw new NotFoundException(
                    messageAr: $"لم يتم العثور على الفريق بالمعرف ({teamId}).",
                    messageEn: $"Team ({teamId}) was not found.");

            Cup? cupForNotification = null;
            CupTeam? rejectedTeam = null;

            await _cupRepo.ExecuteInTransactionAsync(async () =>
            {
                var cup = await _cupRepo.GetByIdForUpdateAsync(cupId)
                    ?? throw new NotFoundException(
                        messageAr: "لم يتم العثور على البطولة المطلوبة.",
                        messageEn: "Cup not found.");

                await RequireAdminOfCup(cup, callerRole, callerYouthCenterId);

                var team = await _cupRepo.GetTeamByIdAsync(teamId)
                    ?? throw new NotFoundException(
                        messageAr: $"لم يتم العثور على الفريق بالمعرف ({teamId}).",
                        messageEn: $"Team ({teamId}) was not found.");

                if (team.CupId != cupId)
                    throw new BusinessException(
                        messageAr: "الفريق لا ينتمي إلى هذه البطولة.",
                        messageEn: "The team does not belong to this cup.");

                if (team.Status != CupTeamStatus.Pending)
                    throw new BusinessException(
                        messageAr: $"يمكن رفض الطلبات المعلقة فقط. الحالة الحالية: '{team.Status}'.",
                        messageEn: $"Only pending requests can be rejected. Current status: '{team.Status}'.");

                await _cupRepo.RejectTeamAsync(teamId);

                cupForNotification = cup;
                rejectedTeam = team;
            });

            if (rejectedTeam?.CaptainUserId is int captainId)
            {
                await notificationService.SendToUserAsync(
                    userId: captainId,
                    title: cupForNotification!.NameEn,
                    body: $"Your team's request to join the \"{cupForNotification.NameEn}\" tournament has been declined.",
                    type: "cup",
                    targetId: cupForNotification.Id);
            }
        }
        #endregion

        // ─────────────────────────────────────────────────────────────────────
        #region MATCH MANAGEMENT
        // ─────────────────────────────────────────────────────────────────────

        public async Task<CupMatchDto> EnterMatchResultAsync(
            int matchId,
            EnterMatchResultDto dto,
            UserRole callerRole,
            int callerYouthCenterId)
        {
            var match = await _cupRepo.GetMatchByIdAsync(matchId)
                ?? throw new NotFoundException(
                    messageAr: $"لم يتم العثور على المباراة بالمعرف ({matchId}).",
                    messageEn: $"Match ({matchId}) was not found.");

            var cup = await _cupRepo.GetByIdAsync(match.CupId)
                    ?? throw new NotFoundException(
                        messageAr: "لم يتم العثور على البطولة المرتبطة بهذه المباراة.",
                        messageEn: "Cup associated with this match was not found.");

            await RequireAdminOfCup(cup, callerRole, callerYouthCenterId);

            if (match.Status == CupMatchStatus.Completed)
                throw new BusinessException(
                    messageAr: "تم إدخال نتيجة هذه المباراة بالفعل.",
                    messageEn: "This match result has already been entered.");

            if (match.TeamAId == null || match.TeamBId == null)
                throw new BusinessException(
                    messageAr: "لا يمكن إدخال نتيجة لمباراة لم يتم تحديد فرقها بعد. انتظر اكتمال الجولة السابقة.",
                    messageEn: "Cannot enter a result for a match that has no assigned teams yet. Wait for the previous round to complete.");

            if (dto.ScoreA < 0 || dto.ScoreB < 0)
                throw new BusinessException(
                    messageAr: "لا يمكن أن تكون النتيجة بالسالب.",
                    messageEn: "Scores cannot be negative.");

            int? winnerId = null;
            var events = await BuildEventsAsync(match, dto);   // يتحقق ويحدّث الكروت في الـ dto

            // ── Group stage ───────────────────────────────────────────────────
            if (match.Stage == CupMatchStage.GroupStage)
            {
                if (dto.ScoreA > dto.ScoreB)
                    winnerId = match.TeamAId;
                else if (dto.ScoreB > dto.ScoreA)
                    winnerId = match.TeamBId;
                await _cupRepo.EnterMatchResultAsync(
                    matchId: matchId,
                    scoreA: dto.ScoreA,
                    scoreB: dto.ScoreB,
                    penaltyScoreA: dto.PenaltyScoreA,
                    penaltyScoreB: dto.PenaltyScoreB,
                    winnerId: winnerId, yellowA: dto.YellowCardsA, yellowB: dto.YellowCardsB, redA: dto.RedCardsA, redB: dto.RedCardsB);
                await UpdateStandings(match, dto);

                var allDone = await _cupRepo.AllGroupMatchesCompletedAsync(match.CupId);
                if (allDone)
                {
                    await _cupRepo.SeedKnockoutMatchesAsync(match.CupId);
                    cup.Status = CupStatus.KnockoutStage;
                    await _cupRepo.UpdateAsync(cup);
                    await NotifyCupStatusChangeAsync(cup);
                }
            }
            // ── Knockout stage ────────────────────────────────────────────────
            else
            {
                if (dto.ScoreA == dto.ScoreB)
                {
                    if (dto.PenaltyScoreA == null || dto.PenaltyScoreB == null)
                        throw new BusinessException(
                            messageAr: "المباراة انتهت بالتعادل. يجب إدخال نتيجة ركلات الترجيح لتحديد الفائز.",
                            messageEn: "The match ended in a draw. Penalty shootout scores are required to determine a winner.");

                    if (dto.PenaltyScoreA < 0 || dto.PenaltyScoreB < 0)
                        throw new BusinessException(
                            messageAr: "لا يمكن أن تكون نتيجة ركلات الترجيح بالسالب.",
                            messageEn: "Penalty shootout scores cannot be negative.");

                    if (dto.PenaltyScoreA == dto.PenaltyScoreB)
                        throw new BusinessException(
                            messageAr: "لا يمكن أن تنتهي ركلات الترجيح بالتعادل.",
                            messageEn: "Penalty shootout cannot end in a draw.");

                    winnerId = dto.PenaltyScoreA > dto.PenaltyScoreB ? match.TeamAId : match.TeamBId;
                }
                else
                {
                    winnerId = dto.ScoreA > dto.ScoreB ? match.TeamAId : match.TeamBId;
                }

                await _cupRepo.EnterMatchResultAsync(
                      matchId: matchId,
                      scoreA: dto.ScoreA,
                      scoreB: dto.ScoreB,
                      penaltyScoreA: dto.PenaltyScoreA,
                      penaltyScoreB: dto.PenaltyScoreB,
                      winnerId: winnerId, yellowA: dto.YellowCardsA, yellowB: dto.YellowCardsB, redA: dto.RedCardsA, redB: dto.RedCardsB);

                await _cupRepo.AdvanceWinnerToNextRoundAsync(
                    match.CupId, match.Round, match.MatchNumber, winnerId!.Value);

                if (match.Stage == CupMatchStage.SemiFinal)
                {
                    int loserId = winnerId == match.TeamAId
                        ? match.TeamBId!.Value
                        : match.TeamAId!.Value;

                    await _cupRepo.AssignThirdPlaceParticipantAsync(match.CupId, loserId);
                }

                if (match.Stage == CupMatchStage.FinalMatch)
                {
                    cup.Status = CupStatus.Completed;
                    await _cupRepo.UpdateAsync(cup);
                    await NotifyCupStatusChangeAsync(cup);
                }
            }
            await _cupRepo.ReplaceMatchEventsAsync(matchId, events);
            var updated = await _cupRepo.GetMatchByIdAsync(matchId);
            var mapped = _mapper.Map<CupMatchDto>(updated);
            await liveNotifier.PublishAsync(cup.Id, mapped);
            return mapped;
            // return _mapper.Map<CupMatchDto>(updated);
        }
        public async Task<IEnumerable<CupMatchEventDto>> GetMatchEventsAsync(int matchId)
        {
            var events = await _cupRepo.GetEventsByMatchAsync(matchId);
            return _mapper.Map<IEnumerable<CupMatchEventDto>>(events);
        }

        public Task<List<TopScorerDto>> GetTopScorersAsync(int cupId, int take = 20) =>
            _cupRepo.GetTopScorersAsync(cupId, Math.Clamp(take, 1, 50));
        public async Task<CupMatchDto> ScheduleMatchAsync(
            int matchId,
            DateTime scheduledAt,
            UserRole callerRole,
            int callerYouthCenterId)
        {
            var match = await _cupRepo.GetMatchByIdAsync(matchId)
                ?? throw new NotFoundException(
                    messageAr: $"لم يتم العثور على المباراة بالمعرف ({matchId}).",
                    messageEn: $"Match ({matchId}) was not found.");

            var cup = await _cupRepo.GetByIdAsync(match.CupId)
                    ?? throw new NotFoundException(
                        messageAr: "لم يتم العثور على البطولة المرتبطة بهذه المباراة.",
                        messageEn: "Cup associated with this match was not found.");

            await RequireAdminOfCup(cup, callerRole, callerYouthCenterId);

            // Flutter بيبعت وقت محلي (القاهرة) بدون Z، فنقارن بتوقيت القاهرة
            var nowCairo = CairoClock.Now;
            if (scheduledAt < nowCairo)
                throw new BusinessException(
                    messageAr: "لا يمكن أن يكون موعد المباراة في الماضي.",
                    messageEn: "Scheduled date cannot be in the past.");

            if (match.Status == CupMatchStatus.Completed)
                throw new BusinessException(
                    messageAr: "لا يمكن إعادة جدولة مباراة منتهية.",
                    messageEn: "Cannot reschedule a completed match.");

            var start = TimeOnly.FromDateTime(scheduledAt);
            var end = start.AddMinutes(cup.MatchDurationMinutes + cup.HalftimeMinutes);
            if (end <= start)   // عدّى منتصف الليل
                throw new BusinessException(
                    "المباراة لا يمكن أن تتخطى منتصف الليل.",
                    "A match cannot run past midnight.");

            var conflict = await _availabilityRepo.HasConflictAsync(
                cup.YouthCenterActivityId,
                scheduledAt.Date,
                start,
                end,
                excludeMatchId: matchId);

            if (conflict)
                throw new BusinessException(
                    messageAr: "هذا الموعد محجوز بالفعل أو به مباراة أخرى مجدولة على نفس النشاط.",
                    messageEn: "This time slot is already reserved or has another match scheduled on this activity.");

            match.ScheduledAt = scheduledAt;
            match.IsManuallyScheduled = true;
            match.ReminderSentAt = null;

            if (match.Status == CupMatchStatus.Pending)
                match.Status = CupMatchStatus.Scheduled;
            await _cupRepo.UpdateMatchAsync(match);

            // إشعار الكابتنين (لو موجودين)
            var label = match.TeamA != null && match.TeamB != null
                ? $"{match.TeamA.TeamName} vs {match.TeamB.TeamName}"
                : cup.NameEn;

            var captainIds = new[] { match.TeamA?.CaptainUserId, match.TeamB?.CaptainUserId }
                .Where(x => x.HasValue)
                .Select(x => x!.Value)
                .Distinct();

            foreach (var id in captainIds)
            {
                try
                {
                    await notificationService.SendToUserAsync(
                        userId: id,
                        title: cup.NameEn,
                        body: $"{label}: {scheduledAt:ddd dd MMM, HH:mm}",
                        type: "cup", targetId: cup.Id);
                }
                catch { }
            }
            await liveNotifier.PublishAsync(cup.Id, _mapper.Map<CupMatchDto>(match));
            return _mapper.Map<CupMatchDto>(match);
        }

        public async Task<int> RegenerateScheduleAsync(
            int cupId, bool overwriteManual, UserRole role, int centerId)
        {
            int count = 0;
            Cup? cupRef = null;

            await _cupRepo.ExecuteInTransactionAsync(async () =>
            {
                var cup = await _cupRepo.GetByIdForUpdateAsync(cupId)
                    ?? throw new NotFoundException("Cup", cupId);
                await RequireAdminOfCup(cup, role, centerId);

                if (cup.Status is not (CupStatus.GroupStage or CupStatus.KnockoutStage))
                    throw new BusinessException(
                        "الجدول بيتولد بعد بدء البطولة فقط.",
                        "The schedule can only be generated after the cup has started.");

                cup.ScheduleMode = CupScheduleMode.Automatic;   // يسمح بالتحويل من Manual
                ValidateSchedule(cup);
                await _cupRepo.UpdateAsync(cup);

                count = await scheduler.ScheduleAsync(cup, overwriteManual);
                cupRef = cup;
            });

            if (cupRef != null) await NotifyScheduleReadyAsync(cupRef);
            return count;
        }
        #endregion

        // ─────────────────────────────────────────────────────────────────────
        #region START CUP / REMOVE TEAM
        // ─────────────────────────────────────────────────────────────────────

        public async Task StartCupAsync(int cupId, UserRole callerRole, int callerYouthCenterId)
        {
            Cup? started = null;

            await _cupRepo.ExecuteInTransactionAsync(async () =>
            {
                var cup = await _cupRepo.GetByIdForUpdateAsync(cupId)
                    ?? throw new NotFoundException(
                        messageAr: "لم يتم العثور على البطولة.", messageEn: "Cup not found.");

                await RequireAdminOfCup(cup, callerRole, callerYouthCenterId);

                if (cup.Status != CupStatus.RegistrationOpen)
                    throw new BusinessException(
                        messageAr: "يمكن بدء البطولة فقط أثناء فترة التسجيل.",
                        messageEn: "A cup can only be started while registration is open.");

                var accepted = (await _cupRepo.GetAcceptedTeamsByCupAsync(cupId)).ToList();

                // يتحقق: القسمة على حجم المجموعة + المتأهلين قوة 2
                ValidateCupStructure(cup.Format, accepted.Count, cup.GroupSize,
                    cup.TeamsAdvancingPerGroup, cup.WildcardsAdvancing);
                // الطلبات المعلقة تتقفل
                foreach (var p in (await _cupRepo.GetPendingTeamsByCupAsync(cupId)).ToList())
                    await _cupRepo.RejectTeamAsync(p.Id);

                cup.MaxTeams = accepted.Count;
                cup.CurrentTeamCount = accepted.Count;
                await _cupRepo.UpdateAsync(cup);

                await StartCompetitionAsync(cup);
                started = cup;
            });

            await AfterGroupStageStartedAsync(started!);
        }

        public async Task RemoveTeamAsync(int cupId, int teamId, UserRole callerRole, int callerYouthCenterId)
        {
            CupTeam? removed = null;
            Cup? cupRef = null;

            await _cupRepo.ExecuteInTransactionAsync(async () =>
            {
                var cup = await _cupRepo.GetByIdForUpdateAsync(cupId)
                    ?? throw new NotFoundException(
                        messageAr: "لم يتم العثور على البطولة.", messageEn: "Cup not found.");

                await RequireAdminOfCup(cup, callerRole, callerYouthCenterId);

                if (cup.Status != CupStatus.Draft && cup.Status != CupStatus.RegistrationOpen)
                    throw new BusinessException(
                        messageAr: "لا يمكن حذف فريق بعد بدء البطولة.",
                        messageEn: "Teams cannot be removed after the cup has started.");

                var team = await _cupRepo.GetTeamByIdAsync(teamId)
                    ?? throw new NotFoundException(
                        messageAr: "لم يتم العثور على الفريق.", messageEn: "Team not found.");

                if (team.CupId != cupId)
                    throw new BusinessException(
                        messageAr: "الفريق لا ينتمي لهذه البطولة.",
                        messageEn: "The team does not belong to this cup.");

                if (team.Status == CupTeamStatus.Accepted && cup.CurrentTeamCount > 0)
                {
                    cup.CurrentTeamCount--;
                    await _cupRepo.UpdateAsync(cup);
                }

                await _cupRepo.DeleteTeamAsync(teamId);
                removed = team;
                cupRef = cup;
            });

            // كابتن فاضي = مفيش إشعار
            if (removed!.CaptainUserId is int captainId &&
                captainId != cupRef!.CreatedByAdminId)
            {
                await notificationService.SendToUserAsync(
                    userId: captainId,
                    title: cupRef.NameEn,
                    body: $"Your team \"{removed.TeamName}\" was removed from \"{cupRef.NameEn}\".",
                    type: "cup", targetId: cupRef.Id);
            }
        }
        #endregion

        // ─────────────────────────────────────────────────────────────────────
        #region PRIVATE HELPERS
        // ─────────────────────────────────────────────────────────────────────

        private async Task UpdateStandings(CupMatch match, EnterMatchResultDto dto)
        {
            int fpA = (dto.YellowCardsA ?? 0) + 3 * (dto.RedCardsA ?? 0);
            int fpB = (dto.YellowCardsB ?? 0) + 3 * (dto.RedCardsB ?? 0);

            var (pA, wA, dA, lA, pB, wB, dB, lB) =
                dto.ScoreA > dto.ScoreB ? (3, 1, 0, 0, 0, 0, 0, 1) :
                dto.ScoreB > dto.ScoreA ? (0, 0, 0, 1, 3, 1, 0, 0) :
                                          (1, 0, 1, 0, 1, 0, 1, 0);
            // تحقق (بعد فحص الأهداف السالبة)
            if (new[] { dto.YellowCardsA, dto.YellowCardsB, dto.RedCardsA, dto.RedCardsB }.Any(c => c < 0))
                throw new BusinessException("عدد الكروت لا يمكن أن يكون سالباً.", "Card counts cannot be negative.");
            await _cupRepo.UpdateTeamStandingsAsync(match.TeamAId!.Value, pA, wA, dA, lA, dto.ScoreA, dto.ScoreB, fpA);
            await _cupRepo.UpdateTeamStandingsAsync(match.TeamBId!.Value, pB, wB, dB, lB, dto.ScoreB, dto.ScoreA, fpB);
        }

        private async Task GenerateGroupsAsync(int cupId)
        {
            var cup = await _cupRepo.GetByIdAsync(cupId)
                    ?? throw new NotFoundException(
                        messageAr: "لم يتم العثور على البطولة المطلوبة.",
                        messageEn: "Cup not found.");

            var teams = (await _cupRepo.GetAcceptedTeamsByCupAsync(cupId))
                .OrderBy(_ => Guid.NewGuid())
                .ToList();

            if (teams.Count != cup.MaxTeams)
                throw new BusinessException(
                    messageAr: $"لا يمكن توليد المجموعات: المتوقع {cup.MaxTeams} فرق ولكن تم العثور على {teams.Count} فقط.",
                    messageEn: $"Cannot generate groups: expected {cup.MaxTeams} teams but found {teams.Count}.");

            int groupCount = cup.MaxTeams / cup.GroupSize;

            var groups = Enumerable.Range(1, groupCount)
                .Select(i => new CupGroup
                {
                    CupId = cupId,
                    GroupNumber = i,
                    Name = $"Group {(char)('A' + i - 1)}"
                })
                .ToList();

            await _cupRepo.CreateGroupsAsync(groups);

            var savedGroups = (await _cupRepo.GetGroupsByCupAsync(cupId))
                .OrderBy(g => g.GroupNumber)
                .ToList();

            var assignments = teams
                .Select((team, i) => (
                    TeamId: team.Id,
                    GroupId: savedGroups[i % groupCount].Id))
                .ToList();

            await _cupRepo.AssignGroupsToTeamsAsync(assignments);
        }

        private async Task GenerateGroupMatchesAsync(int cupId)
        {
            var cup = await _cupRepo.GetByIdAsync(cupId)
                    ?? throw new NotFoundException(
                        messageAr: "لم يتم العثور على البطولة المطلوبة.",
                        messageEn: "Cup not found.");

            var groups = (await _cupRepo.GetGroupsByCupAsync(cupId)).ToList();
            var matches = new List<CupMatch>();
            int matchNumber = 1;

            foreach (var group in groups)
            {
                var teams = group.Teams.ToList();

                for (int i = 0; i < teams.Count; i++)
                {
                    for (int j = i + 1; j < teams.Count; j++)
                    {
                        matches.Add(new CupMatch
                        {
                            CupId = cupId,
                            GroupId = group.Id,
                            TeamAId = teams[i].Id,
                            TeamBId = teams[j].Id,
                            Stage = CupMatchStage.GroupStage,
                            Round = 1,
                            MatchNumber = matchNumber++,
                            Status = CupMatchStatus.Pending
                        });
                    }
                }
            }

            CreateKnockoutBracket(cupId, groups.Count, cup.TeamsAdvancingPerGroup,
                                  cup.WildcardsAdvancing, matches); await _cupRepo.CreateMatchesAsync(matches);

            // لو الجدولة فشلت (مفيش مواعيد) ما نكسرش بدء الكأس:
            // المباريات تفضل Pending والأدمن يعمل "إعادة توليد الجدول"
            if (cup.ScheduleMode == CupScheduleMode.Automatic)
            {
                try { await scheduler.ScheduleAsync(cup); }
                catch (BusinessException) { }
            }
        }

        private static void CreateKnockoutBracket(
      int cupId, int groupCount, int teamsAdvancingPerGroup,
      int wildcards, List<CupMatch> matches)
        {
            int knockoutTeams = groupCount * teamsAdvancingPerGroup + wildcards;
            bool isPowerOfTwo = knockoutTeams >= 2 && (knockoutTeams & (knockoutTeams - 1)) == 0;
            if (!isPowerOfTwo)
                throw new BusinessException(
                    messageAr: $"عدد الفرق المتأهلة للأدوار الإقصائية ({knockoutTeams}) يجب أن يكون قوة للعدد 2.",
                    messageEn: $"Number of knockout-stage teams ({knockoutTeams}) must be a power of two.");

            int currentCount = knockoutTeams / 2;
            int round = 2;
            int finalRound = round + (int)Math.Log2(knockoutTeams) - 1;

            while (currentCount >= 1)
            {
                CupMatchStage stage = currentCount switch
                {
                    1 => CupMatchStage.FinalMatch,
                    2 => CupMatchStage.SemiFinal,
                    4 => CupMatchStage.QuarterFinal,
                    8 => CupMatchStage.RoundOf16,
                    _ => CupMatchStage.RoundOf32
                };

                for (int i = 1; i <= currentCount; i++)
                {
                    matches.Add(new CupMatch
                    {
                        CupId = cupId,
                        Stage = stage,
                        Round = round,
                        MatchNumber = i,
                        Status = CupMatchStatus.Pending
                    });
                }

                if (currentCount == 2)
                {
                    matches.Add(new CupMatch
                    {
                        CupId = cupId,
                        Stage = CupMatchStage.ThirdPlace,
                        Round = finalRound,
                        MatchNumber = 2,
                        Status = CupMatchStatus.Pending
                    });
                }

                currentCount /= 2;
                round++;
            }
        }

        /// يبدأ المنافسة حسب نظام الكأس. يُستدعى داخل transaction.
        private async Task StartCompetitionAsync(Cup cup)
        {
            if (cup.Format == CupFormat.SingleElimination)
            {
                await GenerateKnockoutOnlyAsync(cup);
                cup.Status = CupStatus.KnockoutStage;
            }
            else
            {
                await GenerateGroupsAsync(cup.Id);
                await GenerateGroupMatchesAsync(cup.Id);
                cup.Status = CupStatus.GroupStage;
            }
            await _cupRepo.UpdateAsync(cup);
        }

        private async Task GenerateKnockoutOnlyAsync(Cup cup)
        {
            var teams = (await _cupRepo.GetAcceptedTeamsByCupAsync(cup.Id))
                .OrderBy(_ => Guid.NewGuid())          // قرعة عشوائية
                .ToList();

            if (teams.Count < 2 || teams.Count > MaxKnockoutTeams)
                throw new BusinessException(
                    messageAr: $"عدد الفرق في الكأس الإقصائي يجب أن يكون بين 2 و {MaxKnockoutTeams}.",
                    messageEn: $"A knockout cup needs between 2 and {MaxKnockoutTeams} teams.");

            var matches = BracketHelper.Build(cup.Id, teams.Select(t => t.Id).ToList(), firstRound: 1);
            await _cupRepo.CreateMatchesAsync(matches);

            // لو الجدولة فشلت ما نكسرش بدء الكأس، الأدمن يعمل "إعادة توليد الجدول"
            if (cup.ScheduleMode == CupScheduleMode.Automatic)
            {
                try { await scheduler.ScheduleAsync(cup); }
                catch (BusinessException) { }
            }
        }
        // ─── Status Transition Validator ──────────────────────────────────────

        private static void ValidateStatusTransition(CupStatus current, CupStatus next)
        {
            if (current == next) return;

            bool valid = (current, next) switch
            {
                (CupStatus.Draft, CupStatus.RegistrationOpen) => true,
                (CupStatus.Draft, CupStatus.Cancelled) => true,

                (CupStatus.RegistrationOpen, CupStatus.Draft) => true,
                (CupStatus.RegistrationOpen, CupStatus.GroupStage) => true,
                (CupStatus.RegistrationOpen, CupStatus.Cancelled) => true,

                (CupStatus.GroupStage, CupStatus.KnockoutStage) => true,
                (CupStatus.GroupStage, CupStatus.Cancelled) => true,

                (CupStatus.KnockoutStage, CupStatus.Completed) => true,
                (CupStatus.KnockoutStage, CupStatus.Cancelled) => true,

                _ => false
            };

            if (!valid)
                throw new BusinessException(
                    messageAr: $"انتقال الحالة غير مسموح به: '{current}' ← '{next}'. الانتقالات المسموح بها من '{current}': {GetAllowedTransitions(current)}.",
                    messageEn: $"Invalid status transition: '{current}' → '{next}'. Allowed from '{current}': {GetAllowedTransitions(current)}.");
        }

        private static string GetAllowedTransitions(CupStatus current) =>
            current switch
            {
                CupStatus.Draft => "RegistrationOpen, Cancelled",
                CupStatus.RegistrationOpen => "Draft, GroupStage, Cancelled",
                CupStatus.GroupStage => "KnockoutStage, Cancelled",
                CupStatus.KnockoutStage => "Completed, Cancelled",
                _ => "none"
            };

        // ─── Structure / Schedule Validation ──────────────────────────────────

        private static void ValidateCupStructure(
      CupFormat format, int maxTeams, int groupSize,
      int teamsAdvancingPerGroup, int wildcards = 0)
        {
            if (maxTeams < 2)
                throw new BusinessException(
                    messageAr: "يجب أن يكون عدد الفرق فريقين على الأقل.",
                    messageEn: "MaxTeams must be at least 2.");

            if (format == CupFormat.SingleElimination)
            {
                if (maxTeams > MaxKnockoutTeams)
                    throw new BusinessException(
                        messageAr: $"الحد الأقصى للفرق في الكأس الإقصائي هو {MaxKnockoutTeams}.",
                        messageEn: $"A knockout cup supports at most {MaxKnockoutTeams} teams.");
                return;   // groupSize / advancing / wildcards مش بيفرقوا هنا
            }

            if (format != CupFormat.RoundRobin)
                throw new BusinessException("نظام البطولة غير صالح.", "Invalid cup format.");

            if (groupSize < 2 || groupSize > maxTeams)
                throw new BusinessException(
                    messageAr: "حجم المجموعة يجب أن يكون بين 2 وعدد الفرق الكلي.",
                    messageEn: "GroupSize must be between 2 and MaxTeams.");

            if (maxTeams % groupSize != 0)
                throw new BusinessException(
                    messageAr: "عدد الفرق يجب أن يقبل القسمة على حجم المجموعة دون باقٍ.",
                    messageEn: "MaxTeams must be divisible by GroupSize.");

            if (teamsAdvancingPerGroup < 1 || teamsAdvancingPerGroup >= groupSize)
                throw new BusinessException(
                    messageAr: "عدد المتأهلين يجب أن يكون واحدًا على الأقل وأقل من حجم المجموعة.",
                    messageEn: "TeamsAdvancingPerGroup must be at least 1 and less than GroupSize.");

            int groupCount = maxTeams / groupSize;

            if (wildcards < 0 || (wildcards > 0 && wildcards >= groupCount))
                throw new BusinessException(
                    messageAr: "عدد المتأهلين الإضافيين يجب أن يكون أقل من عدد المجموعات.",
                    messageEn: "Wildcard teams must be fewer than the number of groups.");

            int knockoutTeams = groupCount * teamsAdvancingPerGroup + wildcards;
            bool isPowerOfTwo = knockoutTeams >= 2 && (knockoutTeams & (knockoutTeams - 1)) == 0;

            if (!isPowerOfTwo)
                throw new BusinessException(
                    messageAr: $"عدد المتأهلين للأدوار الإقصائية ({knockoutTeams}) يجب أن يكون قوة للعدد 2.",
                    messageEn: $"The number of knockout teams ({knockoutTeams}) must be a power of 2.");
        }
        private static void ValidateSchedule(Cup c)
        {
            if (c.MatchDurationMinutes is < 10 or > 180)
                throw new BusinessException("مدة المباراة غير صالحة.", "Match duration must be 10–180 minutes.");
            if (c.HalftimeMinutes is < 0 or > 30)
                throw new BusinessException("مدة الاستراحة بين الشوطين غير صالحة.", "Halftime must be 0–30 minutes.");
            if (c.BreakBetweenMatchesMinutes is < 0 or > 60)
                throw new BusinessException("الاستراحة بين المباريات غير صالحة.", "Break between matches must be 0–60 minutes.");
            if (c.RestDaysBetweenRounds is < 0 or > 14)
                throw new BusinessException("عدد أيام الراحة غير صالح.", "Rest days must be 0–14.");
            if (c.PlayDaysMask is < 1 or > 127)
                throw new BusinessException("اختر يوم لعب واحد على الأقل.", "Select at least one play day.");

            if (c.ScheduleMode != CupScheduleMode.Automatic) return;

            if (c.DailyStartTime is null || c.DailyEndTime is null)
                throw new BusinessException("حدد وقت البداية والنهاية.", "Start and end times are required.");
            if (c.DailyEndTime <= c.DailyStartTime)
                throw new BusinessException("وقت النهاية يجب أن يكون بعد البداية.", "End time must be after start time.");

            var slot = c.MatchDurationMinutes + c.HalftimeMinutes;
            if ((c.DailyEndTime.Value - c.DailyStartTime.Value).TotalMinutes < slot)
                throw new BusinessException("الفترة اليومية أقصر من وقت المباراة.", "Daily window is shorter than one match.");
        }

        public Task CancelMyJoinRequestAsync(int cupId, int userId)
        {
            throw new NotImplementedException();
        }

        public async Task<(IEnumerable<CupDto> Items, int Total)> GetPagedAsync(CupListQuery query)
        {
            (IEnumerable<Cup> cups, int total) = await _cupRepo.GetPagedAsync(query);
            return (_mapper.Map<IEnumerable<CupDto>>(cups), total);
        }

        // مين يعدّل قائمة فريق: كابتنه، أو أدمن مركز الكأس
        private async Task EnsureCanEditRosterAsync(
            CupTeam team, Cup cup, int callerUserId, UserRole role, int callerYouthCenterId)
        {
            bool isAdmin = role is UserRole.Admin or UserRole.SuperAdmin;

            if (isAdmin)
            {
                await RequireSameCenter(cup, callerYouthCenterId);
            }
            else if (team.CaptainUserId != callerUserId)
            {
                throw new UnauthorizedAccessException();
            }

            // القفل: بعد بدء الكأس الكابتن ما يعدّلش. الأدمن بس يصلّح الغلطات.
            bool locked = cup.Status is not (CupStatus.Draft or CupStatus.RegistrationOpen);
            if (locked && !isAdmin)
                throw new BusinessException(
                    messageAr: "تم قفل قائمة اللاعبين بعد بدء البطولة. تواصل مع إدارة المركز لأي تعديل.",
                    messageEn: "The roster is locked after the cup has started. Contact the center admin for changes.");

            if (cup.Status is CupStatus.Completed or CupStatus.Cancelled)
                throw new BusinessException(
                    messageAr: "لا يمكن تعديل القوائم في بطولة منتهية أو ملغاة.",
                    messageEn: "Rosters cannot be changed in a finished or cancelled cup.");
        }

        public async Task<IEnumerable<CupPlayerDto>> GetPlayersAsync(int teamId)
        {
            var players = await _cupRepo.GetPlayersByTeamAsync(teamId);
            return _mapper.Map<IEnumerable<CupPlayerDto>>(players);
        }

        public async Task<CupPlayerDto> AddPlayerAsync(
            int teamId, AddPlayerDto dto, int callerUserId, UserRole role, int callerYouthCenterId)
        {
            var team = await _cupRepo.GetTeamByIdAsync(teamId)
                ?? throw new NotFoundException("Team", teamId);
            var cup = await _cupRepo.GetByIdAsync(team.CupId)
                ?? throw new NotFoundException("Cup", team.CupId);

            if (team.Status != CupTeamStatus.Accepted && team.Status != CupTeamStatus.Pending)
                throw new BusinessException("لا يمكن إضافة لاعبين لفريق مرفوض.", "Cannot add players to a rejected team.");

            await EnsureCanEditRosterAsync(team, cup, callerUserId, role, callerYouthCenterId);

            var name = dto.Name.Trim();
            if (name.Length < 2)
                throw new BusinessException("اسم اللاعب قصير جداً.", "Player name is too short.");

            var existing = await _cupRepo.GetPlayersByTeamAsync(teamId);
            if (existing.Count >= MaxPlayersPerTeam)
                throw new BusinessException(
                    $"الحد الأقصى للاعبين في الفريق {MaxPlayersPerTeam}.",
                    $"A team can have at most {MaxPlayersPerTeam} players.");

            if (dto.ShirtNumber != null && existing.Any(p => p.ShirtNumber == dto.ShirtNumber))
                throw new BusinessException("رقم القميص مستخدم بالفعل.", "That shirt number is already taken.");

            if (dto.UserId != null)
            {
                var user = await userRepo.GetByIdAsync(dto.UserId.Value);
                if (user is null || user.IsDeleted)
                    throw new BusinessException("المستخدم غير موجود.", "User not found.");
                if (existing.Any(p => p.UserId == dto.UserId))
                    throw new BusinessException("اللاعب مسجل بالفعل في الفريق.", "This player is already on the team.");
                // نفس اللاعب في فريقين مختلفين في نفس الكأس
                var cupPlayers = await _cupRepo.GetPlayersByCupAsync(cup.Id);
                if (cupPlayers.Any(p => p.UserId == dto.UserId))
                    throw new BusinessException(
                        "اللاعب مسجل بالفعل في فريق آخر بنفس البطولة.",
                        "This player is already registered with another team in this cup.");
            }

            var player = await _cupRepo.CreatePlayerAsync(new CupPlayer
            {
                TeamId = teamId,
                UserId = dto.UserId,
                Name = name,
                ShirtNumber = dto.ShirtNumber
            });

            // إشعار اللاعب المربوط (لو مش هو اللي أضاف نفسه)
            if (dto.UserId != null && dto.UserId != callerUserId)
            {
                try
                {
                    await notificationService.SendToUserAsync(
                        userId: dto.UserId.Value, title: cup.NameEn,
                        body: $"You were added to team \"{team.TeamName}\" in \"{cup.NameEn}\".",
                        type: "cup", targetId: cup.Id);
                }
                catch { }
            }

            return _mapper.Map<CupPlayerDto>(player);
        }

        public async Task<CupPlayerDto> UpdatePlayerAsync(
            int playerId, UpdatePlayerDto dto, int callerUserId, UserRole role, int callerYouthCenterId)
        {
            var player = await _cupRepo.GetPlayerByIdAsync(playerId)
                ?? throw new NotFoundException("Player", playerId);
            var team = player.Team;
            var cup = await _cupRepo.GetByIdAsync(team.CupId)
                ?? throw new NotFoundException("Cup", team.CupId);

            await EnsureCanEditRosterAsync(team, cup, callerUserId, role, callerYouthCenterId);

            if (dto.ShirtNumber != null)
            {
                var mates = await _cupRepo.GetPlayersByTeamAsync(team.Id);
                if (mates.Any(p => p.Id != playerId && p.ShirtNumber == dto.ShirtNumber))
                    throw new BusinessException("رقم القميص مستخدم بالفعل.", "That shirt number is already taken.");
            }

            player.Name = dto.Name.Trim();
            player.ShirtNumber = dto.ShirtNumber;
            await _cupRepo.UpdatePlayerAsync(player);
            return _mapper.Map<CupPlayerDto>(player);
        }

        public async Task DeletePlayerAsync(
            int playerId, int callerUserId, UserRole role, int callerYouthCenterId)
        {
            var player = await _cupRepo.GetPlayerByIdAsync(playerId)
                ?? throw new NotFoundException("Player", playerId);
            var cup = await _cupRepo.GetByIdAsync(player.Team.CupId)
                ?? throw new NotFoundException("Cup", player.Team.CupId);

            await EnsureCanEditRosterAsync(player.Team, cup, callerUserId, role, callerYouthCenterId);

            // لاعب سجّل أحداث: الحذف هيكسر الإحصائيات
            if (await _cupRepo.PlayerHasEventsAsync(playerId))
                throw new BusinessException(
                    "لا يمكن حذف لاعب لديه أحداث مسجلة في المباريات.",
                    "Cannot delete a player who has recorded match events.");

            await _cupRepo.DeletePlayerAsync(playerId);
        }

        private const int MaxPlayersPerTeam = 25;

        private async Task<List<CupMatchEvent>> BuildEventsAsync(CupMatch match, EnterMatchResultDto dto)
        {
            var input = dto.Events ?? [];
            if (input.Count == 0) return [];

            var players = (await _cupRepo.GetPlayersByCupAsync(match.CupId)).ToDictionary(p => p.Id);
            var result = new List<CupMatchEvent>();
            int goalsA = 0, goalsB = 0;

            foreach (var e in input)
            {
                if (e.TeamId != match.TeamAId && e.TeamId != match.TeamBId)
                    throw new BusinessException("الحدث لا ينتمي لأحد فريقي المباراة.", "Event team is not in this match.");

                if (e.PlayerId != null)
                {
                    if (!players.TryGetValue(e.PlayerId.Value, out var p) || p.TeamId != e.TeamId)
                        throw new BusinessException("اللاعب لا ينتمي للفريق المحدد.", "Player does not belong to the given team.");
                }

                if (e.Type is CupEventType.Goal or CupEventType.Assist or CupEventType.YellowCard or CupEventType.RedCard
                    && e.PlayerId == null)
                    throw new BusinessException("يجب تحديد اللاعب لهذا الحدث.", "A player is required for this event.");

                if (e.Type == CupEventType.Assist)
                {
                    if (e.RelatedPlayerId == null || e.RelatedPlayerId == e.PlayerId ||
                        !players.TryGetValue(e.RelatedPlayerId.Value, out var scorer) || scorer.TeamId != e.TeamId)
                        throw new BusinessException(
                            "التمريرة الحاسمة يجب أن تُربط بهدف لزميل في نفس الفريق.",
                            "An assist must reference a goal by a teammate.");
                }

                // الهدف يُحسب للفريق صاحب الحدث، والعكسي للمنافس
                if (e.Type == CupEventType.Goal)
                { if (e.TeamId == match.TeamAId) goalsA++; else goalsB++; }
                else if (e.Type == CupEventType.OwnGoal)
                { if (e.TeamId == match.TeamAId) goalsB++; else goalsA++; }

                result.Add(new CupMatchEvent
                {
                    MatchId = match.Id,
                    TeamId = e.TeamId,
                    PlayerId = e.PlayerId,
                    RelatedPlayerId = e.RelatedPlayerId,
                    Type = e.Type,
                    Minute = e.Minute
                });
            }

            // لو الأدمن سجّل أهداف، لازم تطابق النتيجة (وإلا الإحصائيات تتناقض)
            bool anyGoals = result.Any(x => x.Type is CupEventType.Goal or CupEventType.OwnGoal);
            if (anyGoals && (goalsA != dto.ScoreA || goalsB != dto.ScoreB))
                throw new BusinessException(
                    $"الأهداف المسجلة ({goalsA}-{goalsB}) لا تطابق النتيجة ({dto.ScoreA}-{dto.ScoreB}).",
                    $"Recorded goals ({goalsA}-{goalsB}) do not match the score ({dto.ScoreA}-{dto.ScoreB}).");

            // الكروت من الأحداث تحل محل الإدخال اليدوي
            bool anyCards = result.Any(x => x.Type is CupEventType.YellowCard or CupEventType.RedCard);
            if (anyCards)
            {
                int C(CupEventType t, int? team) => result.Count(x => x.Type == t && x.TeamId == team);
                dto.YellowCardsA = C(CupEventType.YellowCard, match.TeamAId);
                dto.YellowCardsB = C(CupEventType.YellowCard, match.TeamBId);
                dto.RedCardsA = C(CupEventType.RedCard, match.TeamAId);
                dto.RedCardsB = C(CupEventType.RedCard, match.TeamBId);
            }

            return result;
        }
        #endregion

    }
}