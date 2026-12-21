-- Apply all batches together after 107. Bind @AppLogin in the last batch.
-- One exception per student and batch. A request is not a roster entry or a seat reservation.
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF NOT EXISTS (SELECT 1 FROM dbo.Permission WHERE Code='late.review')
BEGIN
    INSERT dbo.Permission(Code, Label) VALUES ('late.review', N'审批个人补报');
    INSERT dbo.RolePermission(RoleId, PermissionCode)
    SELECT r.Id, 'late.review' FROM dbo.Role r
    WHERE r.Name=N'管理员' AND EXISTS
        (SELECT 1 FROM dbo.RolePermission p WHERE p.RoleId=r.Id AND p.PermissionCode='role.grant');
    IF @@ROWCOUNT<>1 THROW 52500,'Check built-in administrator role.',1;
END;
IF OBJECT_ID('dbo.LateRequest','U') IS NULL
BEGIN
    CREATE TABLE dbo.LateRequest
    (
        Id bigint IDENTITY PRIMARY KEY,
        StudentId bigint NOT NULL REFERENCES dbo.Student(UserId),
        BatchId bigint NOT NULL REFERENCES dbo.Batch(Id),
        TopicId bigint NOT NULL REFERENCES dbo.Topic(Id),
        Reason nvarchar(500) NOT NULL,
        Statement nvarchar(2000) NOT NULL,
        RequestedAt datetime2(7) NOT NULL,
        Deadline datetime2(7) NOT NULL,
        Decision varchar(8) NULL,
        DecidedBy bigint NULL REFERENCES dbo.Account(Id),
        DecidedAt datetime2(7) NULL,
        Feedback nvarchar(500) NULL,
        ApplicationId bigint NULL REFERENCES dbo.Application(Id),
        RV rowversion NOT NULL,
        CONSTRAINT UQ_Late_StudentBatch UNIQUE (StudentId,BatchId),
        CONSTRAINT CK_Late_Content CHECK (LEN(Reason)>0 AND LEN(Statement)>0 AND RequestedAt<Deadline),
        CONSTRAINT CK_Late_Decision CHECK
        (
            (Decision IS NULL AND DecidedBy IS NULL AND DecidedAt IS NULL AND Feedback IS NULL AND ApplicationId IS NULL)
            OR (Decision IS NOT NULL AND DecidedBy IS NOT NULL AND DecidedBy<>StudentId
                AND DecidedAt IS NOT NULL AND DecidedAt>=RequestedAt AND DecidedAt<Deadline
                AND ((Decision='Accepted' AND ApplicationId IS NOT NULL AND Feedback IS NULL)
                  OR (Decision='Declined' AND ApplicationId IS NULL AND Feedback IS NOT NULL AND LEN(Feedback)>0)))
        )
    );
    CREATE INDEX IX_Late_Decision ON dbo.LateRequest(Decision, Deadline, Id);
END;
GO
-- The same predicate is evaluated on opening the form, requesting and approving.
-- Avoid disclosing hidden decisions through an eligibility error.
CREATE OR ALTER FUNCTION dbo.LateEligibility(@StudentId bigint, @TopicId bigint, @Now datetime2(7), @Manage bit)
RETURNS TABLE AS RETURN
(
    SELECT t.Id TopicId, t.Title, b.Id BatchId, b.SchoolYear, b.ReviewEnd, u.DisplayName LeadName,
        CASE
          WHEN @Now<b.RegEnd OR @Now<b.ReviewStart OR @Now>=b.ReviewEnd OR b.ResultsPublishedAt IS NOT NULL THEN 52502
          WHEN t.State<>'Published' OR t.ClosedAt IS NOT NULL THEN 52503
          WHEN EXISTS (SELECT 1 FROM dbo.Application a JOIN dbo.Topic x ON x.Id=a.TopicId
                       WHERE a.StudentId=@StudentId AND x.BatchId=b.Id) THEN 52504
          WHEN NOT EXISTS (SELECT 1 FROM dbo.Account s JOIN dbo.EffectivePermission p ON p.UserId=s.Id
                           WHERE s.Id=@StudentId AND s.Enabled=1 AND s.MustChangePassword=0
                             AND p.PermissionCode='application.submit')
            OR EXISTS (SELECT 1 FROM dbo.Application a JOIN dbo.Topic x ON x.Id=a.TopicId JOIN dbo.Batch y ON y.Id=x.BatchId
                       WHERE a.StudentId=@StudentId AND a.State='Approved'
                         AND (@Manage=1 OR y.ResultMode='Immediate' OR y.ResultsPublishedAt IS NOT NULL)) THEN 52505
          -- Unpublished counts must not be inferable by probing the request form. Only the
          -- approver can check hidden seats and admissions before creating a real application.
          WHEN (@Manage=1 OR b.ResultMode='Immediate') AND t.Quota<=ISNULL(c.Approved,0) THEN 52506
          ELSE 0 END Issue
    FROM dbo.Topic t JOIN dbo.Batch b ON b.Id=t.BatchId JOIN dbo.Account u ON u.Id=t.LeadId
    LEFT JOIN dbo.TopicCounts c ON c.TopicId=t.Id WHERE t.Id=@TopicId
);
GO
CREATE OR ALTER PROCEDURE dbo.LateRead
    @UserId bigint, @SessionVersion int, @Manage bit, @TopicId bigint=NULL, @Offset bigint=0
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SNAPSHOT;
    BEGIN TRANSACTION;
    IF @Manage IS NULL OR @Offset IS NULL OR @Offset<0 OR NOT EXISTS
    (SELECT 1 FROM dbo.Account u JOIN dbo.EffectivePermission p ON p.UserId=u.Id
     WHERE u.Id=@UserId AND u.SessionVersion=@SessionVersion AND u.Enabled=1 AND u.MustChangePassword=0
       AND ((@Manage=1 AND p.PermissionCode='late.review' AND @TopicId IS NULL)
         OR (@Manage=0 AND p.PermissionCode='application.submit' AND EXISTS(SELECT 1 FROM dbo.Student WHERE UserId=u.Id))))
        THROW 52501,'Late request access denied.',1;
    DECLARE @Now datetime2(7)=SYSUTCDATETIME();
    SELECT e.TopicId,e.Title,e.SchoolYear,e.LeadName,e.ReviewEnd,
           CASE WHEN EXISTS(SELECT 1 FROM dbo.LateRequest WHERE StudentId=@UserId AND BatchId=e.BatchId)
                THEN 52507 ELSE e.Issue END
    FROM dbo.LateEligibility(@UserId,@TopicId,@Now,0) e WHERE @Manage=0 AND @TopicId IS NOT NULL
      AND EXISTS(SELECT 1 FROM dbo.Topic WHERE Id=e.TopicId AND State='Published');

    SELECT r.Id,r.StudentId,r.TopicId,b.SchoolYear,r.RequestedAt,r.Decision,
           CASE WHEN r.Deadline<b.ReviewEnd THEN r.Deadline ELSE b.ReviewEnd END Due,
           CASE WHEN r.Decision IS NOT NULL THEN r.Decision
                WHEN @Now>=r.Deadline OR @Now>=b.ReviewEnd OR b.ResultsPublishedAt IS NOT NULL THEN 'Expired'
                ELSE 'Waiting' END CurrentState
    INTO #Items FROM dbo.LateRequest r JOIN dbo.Batch b ON b.Id=r.BatchId
    WHERE @Manage=1 OR r.StudentId=@UserId;

    SELECT COUNT(*) FROM #Items;
    SELECT i.Id,i.SchoolYear,t.Title,u.DisplayName,s.StudentNo,i.RequestedAt,i.Due,i.CurrentState,
           r.Reason,r.Statement,r.Feedback,r.DecidedAt,r.RV,
           CASE WHEN @Manage=1 AND i.CurrentState='Waiting'
                THEN CASE WHEN i.StudentId=@UserId THEN 52509 ELSE e.Issue END ELSE 0 END
    FROM #Items i JOIN dbo.LateRequest r ON r.Id=i.Id JOIN dbo.Topic t ON t.Id=i.TopicId
    JOIN dbo.Account u ON u.Id=i.StudentId JOIN dbo.Student s ON s.UserId=i.StudentId
    CROSS APPLY dbo.LateEligibility(i.StudentId,i.TopicId,@Now,@Manage) e
    ORDER BY CASE WHEN i.CurrentState='Waiting' THEN 0 ELSE 1 END,
             CASE WHEN i.CurrentState='Waiting' THEN i.Due END,i.Id DESC
    OFFSET @Offset ROWS FETCH NEXT 10 ROWS ONLY;

    -- Offer a short list without bypassing the catalog permission. The full catalog remains searchable.
    IF @Manage=0 AND @TopicId IS NULL AND @Offset=0
       AND EXISTS(SELECT 1 FROM dbo.EffectivePermission WHERE UserId=@UserId AND PermissionCode='topic.catalog')
    BEGIN
        SELECT TOP (5) e.TopicId,e.Title,e.SchoolYear,e.LeadName,e.ReviewEnd
        FROM dbo.Topic x CROSS APPLY dbo.LateEligibility(@UserId,x.Id,@Now,0) e
        WHERE e.Issue=0 AND NOT EXISTS
            (SELECT 1 FROM dbo.LateRequest WHERE StudentId=@UserId AND BatchId=e.BatchId)
        ORDER BY e.ReviewEnd,e.TopicId;
    END;
    COMMIT;
END;
GO
CREATE OR ALTER PROCEDURE dbo.LateSubmit
    @UserId bigint, @SessionVersion int, @TopicId bigint, @Reason nvarchar(max), @Statement nvarchar(max)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @Lock int;
        EXEC @Lock=sys.sp_getapplock @Resource='Graduation.Write.v1',@LockMode='Exclusive',
            @LockOwner='Transaction',@DbPrincipal='public',@LockTimeout=3000;
        IF @Lock<0 THROW 51001,'Write unavailable.',1;
        IF NOT EXISTS (SELECT 1 FROM dbo.Student s JOIN dbo.Account u ON u.Id=s.UserId
            JOIN dbo.EffectivePermission p ON p.UserId=u.Id
            WHERE s.UserId=@UserId AND u.SessionVersion=@SessionVersion AND u.Enabled=1
              AND u.MustChangePassword=0 AND p.PermissionCode='application.submit')
            THROW 52501,'Student access denied.',1;
        DECLARE @Space nvarchar(8)=NCHAR(9)+NCHAR(10)+NCHAR(13)+NCHAR(32)+NCHAR(160)+NCHAR(12288);
        SELECT @Reason=TRIM(@Space FROM @Reason),@Statement=TRIM(@Space FROM @Statement);
        IF @Reason IS NULL OR @Statement IS NULL OR DATALENGTH(@Reason) NOT BETWEEN 2 AND 1000
           OR DATALENGTH(@Statement) NOT BETWEEN 2 AND 4000 THROW 52508,'Invalid text.',1;
        DECLARE @Now datetime2(7)=SYSUTCDATETIME(),@Batch bigint,@End datetime2(7),@Issue int;
        SELECT @Batch=BatchId,@End=ReviewEnd,@Issue=Issue FROM dbo.LateEligibility(@UserId,@TopicId,@Now,0);
        IF @Batch IS NULL THROW 52503,'Unavailable topic.',1;
        IF EXISTS (SELECT 1 FROM dbo.LateRequest WHERE StudentId=@UserId AND BatchId=@Batch)
            THROW 52507,'Request already exists.',1;
        IF @Issue<>0 THROW @Issue,'Not eligible for this request.',1;
        INSERT dbo.LateRequest(StudentId,BatchId,TopicId,Reason,Statement,RequestedAt,Deadline)
            VALUES(@UserId,@Batch,@TopicId,@Reason,@Statement,@Now,@End);
        INSERT dbo.AuditLog(OperatorId,ActionCode,ObjectType,ObjectId)
            VALUES(@UserId,'late.submit','late',SCOPE_IDENTITY());
        COMMIT;
    END TRY
    BEGIN CATCH
        IF XACT_STATE()<>0 ROLLBACK;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE dbo.LateDecide
    @UserId bigint, @SessionVersion int, @Id bigint, @Version varbinary(max), @Accept bit, @Feedback nvarchar(max)=NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @Lock int;
        EXEC @Lock=sys.sp_getapplock @Resource='Graduation.Write.v1',@LockMode='Exclusive',
            @LockOwner='Transaction',@DbPrincipal='public',@LockTimeout=3000;
        IF @Lock<0 THROW 51001,'Write unavailable.',1;
        IF NOT EXISTS (SELECT 1 FROM dbo.Account u JOIN dbo.EffectivePermission p ON p.UserId=u.Id
            WHERE u.Id=@UserId AND u.SessionVersion=@SessionVersion AND u.Enabled=1 AND u.MustChangePassword=0
              AND p.PermissionCode='late.review') THROW 52501,'Review access denied.',1;
        DECLARE @Now datetime2(7)=SYSUTCDATETIME(),@Student bigint,@Topic bigint,@Statement nvarchar(2000),
                @Deadline datetime2(7),@Issue int,@Application bigint;
        SELECT @Student=r.StudentId,@Topic=r.TopicId,@Statement=r.Statement,@Deadline=r.Deadline,@Issue=e.Issue
        FROM dbo.LateRequest r CROSS APPLY dbo.LateEligibility(r.StudentId,r.TopicId,@Now,1) e
        WHERE r.Id=@Id AND r.RV=@Version AND DATALENGTH(@Version)=8 AND r.Decision IS NULL AND r.BatchId=e.BatchId;
        IF @Student IS NULL THROW 52510,'Request has changed.',1;
        IF @Student=@UserId THROW 52509,'Self approval forbidden.',1;
        IF @Now>=@Deadline OR @Issue=52502 THROW 52502,'Review window closed.',1;
        IF @Accept IS NULL THROW 52508,'Explicit decision required.',1;
        IF @Accept=1
        BEGIN
            IF @Issue<>0 THROW @Issue,'No longer eligible.',1;
            SET @Feedback=NULL;
            INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt)
                VALUES(@Topic,@Student,@Statement,'Pending',@Now);
            SET @Application=SCOPE_IDENTITY();
        END
        ELSE
        BEGIN
            SET @Feedback=TRIM(NCHAR(9)+NCHAR(10)+NCHAR(13)+NCHAR(32)+NCHAR(160)+NCHAR(12288) FROM @Feedback);
            IF @Feedback IS NULL OR DATALENGTH(@Feedback) NOT BETWEEN 2 AND 1000 THROW 52508,'Reason required.',1;
        END;
        UPDATE dbo.LateRequest SET Decision=IIF(@Accept=1,'Accepted','Declined'),DecidedBy=@UserId,
            DecidedAt=@Now,Feedback=@Feedback,ApplicationId=@Application WHERE Id=@Id;
        INSERT dbo.AuditLog(OperatorId,ActionCode,ObjectType,ObjectId)
            VALUES(@UserId,IIF(@Accept=1,'late.accept','late.decline'),'late',@Id);
        COMMIT;
    END TRY
    BEGIN CATCH
        IF XACT_STATE()<>0 ROLLBACK;
        THROW;
    END CATCH;
END;
GO
IF @AppLogin IS NULL OR USER_ID(@AppLogin) IS NULL OR @AppLogin IN (N'dbo',N'guest',N'public')
    THROW 52500,'Use a dedicated application user.',1;
DECLARE @UserName nvarchar(258)=QUOTENAME(@AppLogin);
EXEC(N'GRANT EXECUTE ON OBJECT::dbo.LateRead TO '+@UserName
    +N'; GRANT EXECUTE ON OBJECT::dbo.LateSubmit TO '+@UserName
    +N'; GRANT EXECUTE ON OBJECT::dbo.LateDecide TO '+@UserName+N';');
