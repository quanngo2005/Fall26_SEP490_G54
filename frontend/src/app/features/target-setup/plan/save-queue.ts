import { HttpErrorResponse } from '@angular/common/http';
import { WritableSignal } from '@angular/core';
import { Observable, take } from 'rxjs';

/** What a save leads to: `show` puts the server's answer on screen, `saved` follows every save that succeeded. */
export interface SaveAnswer {
  readonly show: () => void;
  readonly saved?: () => void;
}

/**
 * The saves of a plan, one after the other. What is typed stays on screen meanwhile and only the answer to the last
 * save replaces it: an earlier answer would put old numbers back, and the next edit of the row would save them.
 */
export class SaveQueue {
  private readonly waiting: Observable<SaveAnswer>[] = [];
  private readonly saved: (() => void)[] = [];
  private show: () => void = () => undefined;
  private running = false;

  constructor(
    private readonly saving: WritableSignal<boolean>,
    private readonly failed: (error: HttpErrorResponse) => void,
  ) {}

  /** `restore` puts back what was on screen before the save, for when nothing gets saved. */
  add(save: Observable<SaveAnswer>, restore: () => void): void {
    this.waiting.push(save);
    if (!this.running) {
      this.running = true;
      this.show = restore;
      this.saving.set(true);
      this.next();
    }
  }

  private next(): void {
    const save = this.waiting.shift();
    if (!save) {
      this.running = false;
      this.saving.set(false);
      this.saved.splice(0).forEach((done) => done());
      this.show();
      return;
    }
    save.pipe(take(1)).subscribe({
      next: (answer) => {
        this.show = answer.show;
        if (answer.saved) {
          this.saved.push(answer.saved);
        }
      },
      error: (error: HttpErrorResponse) => {
        this.failed(error);
        this.next();
      },
      complete: () => this.next(),
    });
  }
}
