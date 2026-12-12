@title UC061 Reply to Target Feedback
@actor Department Manager
@ctrl MyTargetsController
@svc MyTargetsService

User -> UI : Reply to employee feedback
UI -> Ctrl : POST /my-targets/feedback/{feedbackId}/reply
activate Ctrl
Ctrl -> Svc : ReplyFeedbackAsync(userId, feedbackId, request)
activate Svc
ERRALT reply is blank ; ValidationException ; 400 Bad Request
ERRALT reply is longer than 500 characters ; BusinessRuleException (MAX_LENGTH_EXCEEDED) ; 422 Unprocessable Entity
R TargetAssignmentFeedbacks.Query(feedbackId, +TargetAssignment, +Kpi, +Employee) ; SELECT TargetAssignmentFeedback, TargetAssignment, KpiDefinition, Employee ; TargetAssignmentFeedback, TargetAssignment, KpiDefinition, Employee ; feedback
ERRALT feedback not found ; NotFoundException ; 404 Not Found
ACCESS
Svc -> Svc : set Reply, RepliedBy, RepliedAt
SAVE ; TargetAssignmentFeedback
LOG LogAsync(Reply, tier 3, basis REPLY)
Svc --> Ctrl : TargetFeedbackDto
deactivate Svc
Ctrl --> UI : 200 OK ApiResponse<TargetFeedbackDto>
deactivate Ctrl
UI --> User : Show reply on the feedback
