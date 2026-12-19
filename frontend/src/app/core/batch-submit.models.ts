export interface BulkSubmitFailure {
  id: string;
  code: string | null;
  message: string;
}

export interface BulkSubmitResult {
  succeededCount: number;
  failedCount: number;
  succeededIds: string[];
  failed: BulkSubmitFailure[];
}

export interface BulkSubmitCandidate {
  id: string;
  code: string;
  name: string;
  meta?: string;
}
