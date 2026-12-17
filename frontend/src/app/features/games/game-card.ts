import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  input,
  output,
  viewChild,
} from '@angular/core';
import { CardTiltDirective } from './card-tilt';
import { GameImageComponent } from './game-image';
import { GameSummary } from './models/game';

export const GAME_CARD_ASPECT_RATIO = '3 / 4';
export const CATALOG_ART_ASPECT_RATIO = '16 / 9';

@Component({
  selector: 'app-game-card',
  imports: [CardTiltDirective, GameImageComponent],
  templateUrl: './game-card.html',
  styleUrl: './game-card.css',
  host: { class: 'block min-w-0' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class GameCardComponent {
  readonly game =
    input.required<Pick<GameSummary, 'gameId' | 'name' | 'coverUrl' | 'releaseYear'>>();
  readonly priorityCover = input(false);
  readonly landscape = input(false);
  readonly describedBy = input<string>();
  readonly opened = output<HTMLButtonElement>();
  protected readonly aspectRatio = GAME_CARD_ASPECT_RATIO;
  protected readonly artAspectRatio = CATALOG_ART_ASPECT_RATIO;
  private readonly button = viewChild.required<ElementRef<HTMLButtonElement>>('card');

  focus(): void {
    this.button().nativeElement.focus();
  }
}
