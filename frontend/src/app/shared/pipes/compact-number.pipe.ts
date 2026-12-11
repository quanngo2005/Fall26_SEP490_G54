import { inject, Pipe, PipeTransform } from '@angular/core';
import { I18nService } from '../../core/i18n/i18n.service';
import { CompactNumberFormatOptions, formatCompactNumber } from '../utils/number-format.util';

@Pipe({
  name: 'compactNumber',
  standalone: true,
  pure: false,
})
export class CompactNumberPipe implements PipeTransform {
  private readonly i18n = inject(I18nService);

  transform(
    value: number | string | null | undefined,
    options?: Omit<CompactNumberFormatOptions, 'language'>,
  ): string {
    const language = this.i18n.currentLanguage() === 'en' ? 'en' : 'vi';
    return formatCompactNumber(value, { ...options, language });
  }
}
